namespace Shimakaze.Sdk.BaseProtocol.Model;

/// <summary>
/// 字符串实用工具
/// </summary>
internal static class StringExtensions
{
#if NETSTANDARD
    public readonly record struct StringSplitOptionsPolyfill(int Value)
    {
        public static readonly StringSplitOptionsPolyfill TrimEntries = new(2);
        public static implicit operator StringSplitOptionsPolyfill(StringSplitOptions options) => new((int)options);

        public static StringSplitOptionsPolyfill operator |(StringSplitOptionsPolyfill a, StringSplitOptions b) => new(a.Value | (int)b);
    }

    extension(StringSplitOptions options)
    {
        public static StringSplitOptionsPolyfill TrimEntries => StringSplitOptionsPolyfill.TrimEntries;
    }

    extension(string str)
    {
        public string[] Split(char separator, StringSplitOptionsPolyfill options)
        {
            string[] result = Polyfill.Split(str, separator, (StringSplitOptions)options.Value);
            return (options.Value & 2) is not 0
                ? [.. result.Select(x => x.Trim())]
                : result;
        }

        public string[] Split(char separator, int count, StringSplitOptionsPolyfill options)
        {
            string[] result = Polyfill.Split(str, separator, count, (StringSplitOptions)options.Value);
            return (options.Value & 2) is not 0
                ? [.. result.Select(x => x.Trim())]
                : result;
        }

        public string[] Split(string separator, StringSplitOptionsPolyfill options)
        {
            string[] result = Polyfill.Split(str, separator, (StringSplitOptions)options.Value);
            return (options.Value & 2) is not 0
                ? [.. result.Select(x => x.Trim())]
                : result;
        }
    }
#endif
}
