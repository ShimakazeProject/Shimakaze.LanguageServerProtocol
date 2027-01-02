// ---------------------------------------------------------------------------
//  Shimakaze LSP Example – 最简单的 Language Server 实现
//
//  架构:
//    BaseProtocolServer  (Content-Length 帧, stdin/stdout)
//        ↕ MessageReceived / PostMessage
//    LanguageServer       (JSON-RPC + LSP 协议)
//
//  功能:
//    • textDocument/didOpen / didChange / didClose  跟踪打开的文档
//    • textDocument/completion                      返回关键字补全
//    • textDocument/hover                           鼠标悬停提示
//    • 打开/修改文档时发送简单诊断信息 (检测 TODO)
//    • window/logMessage 记录日志
//
//  运行方式:
//    dotnet run --project example/Shimakaze.LSP.Example
//  然后在 VS Code 中配置 LSP 客户端连接此进程的 stdin/stdout。
// ---------------------------------------------------------------------------

using System.IO.Pipelines;
using System.Net.Mime;
using System.Text;
using System.Text.Json;

using Shimakaze.BaseProtocol.Model;
using Shimakaze.BaseProtocol.Server;
using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Completion;
using Shimakaze.LanguageServerProtocol.Model.Delegates;
using Shimakaze.LanguageServerProtocol.Model.Diagnostics;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.General;
using Shimakaze.LanguageServerProtocol.Model.Results;
using Shimakaze.LanguageServerProtocol.Model.TextDocument;
using Shimakaze.LanguageServerProtocol.Model.Window;
using Shimakaze.LanguageServerProtocol.Model.Workspace;
using Shimakaze.LanguageServerProtocol.Server;

// ── 1. 配置服务器能力 ──────────────────────────────────────────────────────

ServerCapabilities capabilities = new()
{
    // 告诉客户端: 以 Full 模式同步文档 (每次发送完整内容)
    TextDocumentSync = TextDocumentSyncKind.Full,

    // 启用补全
    CompletionProvider = new CompletionOptions
    {
        TriggerCharacters = ["."],
    },

    // 启用 Hover
    HoverProvider = true,
};

LanguageServerOptions options = new()
{
    ServerName = "Shimakaze Example LS",
    ServerVersion = "0.1.0",
    Capabilities = capabilities,
    JsonOptions = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = LspJsonSerializerContext.Default,
    },
};

// ── 2. 创建传输层与 LanguageServer ─────────────────────────────────────────

// 传输层: BaseProtocolServer 处理 Content-Length 帧 (stdin / stdout)
using var stdin = Console.OpenStandardInput();
using var stdout = Console.OpenStandardOutput();
using BaseProtocolServer baseServer = new(
    PipeReader.Create(stdin),
    PipeWriter.Create(stdout));

// 出站消息发送回调: JSON 字符串 → UTF-8 字节 → BaseProtocol 消息
options.MessageSender = (json, _) =>
{
    PostJsonMessage(json);
    return ValueTask.CompletedTask;
};

// LSP 层: 默认构造自动装配可注入协作者 (无 DI 容器依赖)
await using LanguageServer server = new(options);

// 订阅生命周期事件 (可选)
server.InitializeCompleted += (_, e) =>
    Console.Error.WriteLine($"[lifecycle] initialize completed (client: {e.InitializeParams.ClientInfo?.Name ?? "unknown"})");
server.Initialized += (_, _) =>
    server.SendLogMessage(MessageType.Info, "Language server initialized.");
server.ShutdownRequested += (_, _) =>
    Console.Error.WriteLine("[lifecycle] shutdown requested");
server.ExitRequested += (_, _) =>
    Console.Error.WriteLine("[lifecycle] exit requested");

// ── 3. 连接入站传输桥 ──────────────────────────────────────────────────────
// incoming: BaseProtocol 消息体 → UTF-8 字符串 → server.DispatchAsync → 发送回复
Dictionary<string, WeakReference<Encoding>> encodingCache = [with(StringComparer.OrdinalIgnoreCase)];
baseServer.MessageReceived += async message =>
{
    if (message.Header.ContentType.MediaType is not MediaTypeNames.Application.Json and not "application/vscode-jsonrpc")
        return; // 只处理 JSON / JSON-RPC 消息

    var encoding = Encoding.UTF8; // 默认 UTF-8
    if (message.Header.ContentType.CharSet is { Length: > 0 } charset)
    {
        if (!encodingCache.TryGetValue(charset, out var weakRef) || !weakRef.TryGetTarget(out var cachedEncoding))
        {
            cachedEncoding = Encoding.GetEncoding(charset);
            encodingCache[charset] = new WeakReference<Encoding>(cachedEncoding);
        }

        encoding = cachedEncoding;
    }

    string json = encoding.GetString(message.Body.Span);

    try
    {
        var reply = await server.DispatchAsync(json).ConfigureAwait(false);
        if (reply is { } element)
            PostJsonMessage(element.GetRawText());
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[dispatch error] {ex}");
    }
};

// ── 4. 维护文档状态 ───────────────────────────────────────────────────────

Dictionary<string, string> documents = [with(StringComparer.Ordinal)];

// ── 5. 注册处理器 ─────────────────────────────────────────────────────────

// 5a. textDocument/didOpen
server.TryAdd<DidOpenTextDocumentNotification>(
    (@params, cancellationToken) =>
    {
        string uri = @params.TextDocument.Uri;
        string text = @params.TextDocument.Text;
        documents[uri] = text;

        server.SendLogMessage(MessageType.Info, $"Opened: {uri}");
        PublishDiagnosticsForDocument(uri, text);
        return Task.CompletedTask;
    });

// 5b. textDocument/didChange (Full sync: 每次替换全部内容)
server.TryAdd<DidChangeTextDocumentNotification>(
    (@params, cancellationToken) =>
    {
        string uri = @params.TextDocument.Uri;
        if (@params.ContentChanges.Count > 0
            && @params.ContentChanges[0].Value is TextDocumentContentChangeWholeDocument change)
        {
            documents[uri] = change.Text;
            PublishDiagnosticsForDocument(uri, change.Text);
        }
        return Task.CompletedTask;
    });

// 5c. textDocument/didClose
server.TryAdd<DidCloseTextDocumentNotification>(
    (@params, cancellationToken) =>
    {
        string uri = @params.TextDocument.Uri;
        documents.Remove(uri);

        // 清空该文档的诊断
        server.SendPublishDiagnostics(uri, []);
        server.SendLogMessage(MessageType.Info, $"Closed: {uri}");
        return Task.CompletedTask;
    });

// 5d. textDocument/completion – 返回几个示例补全项
server.TryAdd<CompletionRequest>(
    (@params, cancellationToken) =>
    {
        var items = new List<CompletionItem>
        {
            new()
            {
                Label       = "hello",
                Kind        = CompletionItemKind.Keyword,
                Detail      = "A friendly greeting",
                InsertText  = "hello, world!",
            },
            new()
            {
                Label       = "shimakaze",
                Kind        = CompletionItemKind.Snippet,
                Detail      = "Insert Shimakaze snippet",
                InsertText  = "// Shimakaze is here! 🚢",
            },
            new()
            {
                Label       = "log",
                Kind        = CompletionItemKind.Function,
                Detail      = "Log a message",
                InsertText  = "Console.WriteLine(\"$0\");",
            },
        };

        return Task.FromResult<CompletionResult?>(
            new CompletionResult(new CompletionList
            {
                IsIncomplete = false,
                Items = items,
            }));
    });

// 5e. textDocument/hover – 鼠标悬停时显示简单提示 (通过源生成器 TryAdd 拦截注册)
server.TryAdd(
    LspMethods.Request.Hover,
    ([JsonRpcParams] HoverParams @params, CancellationToken cancellationToken) => new Hover
    {
        Contents = new MarkupContent
        {
            Kind = MarkupKind.Markdown,
            Value = "**Shimakaze LSP Example** 🚢\n\n这是一个最简单的 Language Server 示例。",
        },
    });

// ── 6. 运行服务器 ───────────────────────────────────────────────────────── // 两个任务并发运行: baseServer 负责
// I/O 与帧编解码 server 负责 JSON-RPC / LSP 协议 任一完成 (例如客户端断开 / exit 通知) 即退出。

var task1 = baseServer.RunAsync();
var task2 = server.RunAsync();
await Task.WhenAll(task2, task1);

// ── 辅助方法 ──────────────────────────────────────────────────────────────

void PostJsonMessage(string json)
{
    byte[] body = Encoding.UTF8.GetBytes(json);
    var header = new BaseProtocolHeader(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Content-Length"] = $"{body.Length}",
        ["Content-Type"] = "application/vscode-jsonrpc; charset=utf-8",
    });
    baseServer.PostMessage(new BaseProtocolMessage(header, body));
}

void PublishDiagnosticsForDocument(string uri, string text)
{
    var diagnostics = new List<Diagnostic>();
    string[] lines = text.Split('\n');

    for (uint i = 0; i < lines.Length; i++)
    {
        string line = lines[i];
        int idx = line.IndexOf("TODO", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            diagnostics.Add(new Diagnostic
            {
                Range = new Shimakaze.LanguageServerProtocol.Model.TextDocument.Range
                {
                    Start = new Position { Line = i, Character = (uint)idx },
                    End = new Position { Line = i, Character = (uint)(idx + 4) },
                },
                Severity = DiagnosticSeverity.Information,
                Source = "shimakaze-example",
                Message = "Found TODO comment",
            });
        }
    }

    server.SendPublishDiagnostics(uri, diagnostics);
}