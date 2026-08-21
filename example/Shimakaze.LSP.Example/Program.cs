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
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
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
};

// ── 2. 创建各层 ────────────────────────────────────────────────────────────

// 传输层: BaseProtocolServer 处理 Content-Length 帧 (stdin / stdout)
using var stdin = Console.OpenStandardInput();
using var stdout = Console.OpenStandardOutput();
using BaseProtocolServer baseServer = new(
    PipeReader.Create(stdin),
    PipeWriter.Create(stdout));

// JSON-RPC 层 — 需要 JsonSerializerOptions
// LSP 层: LanguageServer 现在只依赖 JsonRpcServer，不再依赖 BaseProtocolServer
using LanguageServer server = new(new(JsonSerializerOptions.Default), options);

// ── 3. 连接传输桥 ──────────────────────────────────────────────────────────
//
//  incoming:  BaseProtocol 消息体 → UTF-8 字符串 → RpcServer.DispatchAsync → 发送回复
//  outgoing:  server.MessageToSend (通知/请求) → UTF-8 字节 → BaseProtocol 消息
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

    // 由 JsonRpcServer 调度 (不是 LanguageServer)
    try
    {
        var reply = await server.DispatchAsync(json).ConfigureAwait(false);
        if (reply is { } element)
        {
            string responseJson = element.GetRawText();
            byte[] respBody = Encoding.UTF8.GetBytes(responseJson);
            var respHeader = new BaseProtocolHeader(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Length"] = $"{respBody.Length}",
                ["Content-Type"] = "application/vscode-jsonrpc; charset=utf-8",
            });
            baseServer.PostMessage(new BaseProtocolMessage(respHeader, respBody));
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[dispatch error] {ex}");
    }
};

server.MessageToSend += json =>
{
    byte[] body = Encoding.UTF8.GetBytes(json);
    var header = new BaseProtocolHeader(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Content-Length"] = $"{body.Length}",
        ["Content-Type"] = "application/vscode-jsonrpc; charset=utf-8",
    });
    baseServer.PostMessage(new BaseProtocolMessage(header, body));
};

// ── 4. 维护文档状态 ───────────────────────────────────────────────────────

var documents = new Dictionary<string, string>(StringComparer.Ordinal);

// ── 5. 注册处理器 ─────────────────────────────────────────────────────────

// 5a. textDocument/didOpen
server.Add(LspMethods.Notification.DidOpenTextDocument,
    (DidOpenTextDocumentParams @params) =>
    {
        string uri = @params.TextDocument.Uri;
        string text = @params.TextDocument.Text;
        documents[uri] = text;

        server.SendLogMessage(MessageType.Info, $"Opened: {uri}");
        PublishDiagnosticsForDocument(uri, text);
    });

// 5b. textDocument/didChange (Full sync: 每次替换全部内容)
//     使用 JsonElement 获取原始 JSON 中的 text,
//     因为 TextDocumentContentChangeEvent 是生成的 union 类型。
server.Add(LspMethods.Notification.DidChangeTextDocument,
    (JsonElement @params) =>
    {
        string uri = @params.GetProperty("textDocument").GetProperty("uri").GetString()!;
        var contentChanges = @params.GetProperty("contentChanges");

        if (contentChanges.GetArrayLength() > 0)
        {
            string text = contentChanges[0].GetProperty("text").GetString() ?? string.Empty;
            documents[uri] = text;
            PublishDiagnosticsForDocument(uri, text);
        }
    });

// 5c. textDocument/didClose
server.Add(LspMethods.Notification.DidCloseTextDocument,
    (DidCloseTextDocumentParams @params) =>
    {
        string uri = @params.TextDocument.Uri;
        documents.Remove(uri);

        // 清空该文档的诊断
        server.SendPublishDiagnostics(uri, []);
        server.SendLogMessage(MessageType.Info, $"Closed: {uri}");
    });

// 5d. textDocument/completion – 返回几个示例补全项
server.Add(LspMethods.Request.Completion,
    (CompletionParams @params) =>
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

        return new CompletionList
        {
            IsIncomplete = false,
            Items = items,
        };
    });

// 5e. textDocument/hover – 鼠标悬停时显示简单提示
server.Add(LspMethods.Request.Hover,
    (HoverParams @params) => new Hover
    {
        Contents = new MarkupContent
        {
            Kind = MarkupKind.Markdown,
            Value = "**Shimakaze LSP Example** 🚢\n\n这是一个最简单的 Language Server 示例。",
        },
    });

// ── 6. 运行服务器 ─────────────────────────────────────────────────────────
//
//  两个任务并发运行:
//    baseServer  负责 I/O 与帧编解码
//    server      负责 JSON-RPC / LSP 协议
//  任一完成 (例如客户端断开 / exit 通知) 即退出。

var task1 = baseServer.RunAsync();
var task2 = server.RunAsync();
await Task.WhenAll(task2, task1);

// ── 辅助方法 ──────────────────────────────────────────────────────────────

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
                Range = new Shimakaze.LanguageServerProtocol.Model.Range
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
