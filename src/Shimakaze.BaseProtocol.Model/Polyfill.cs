namespace Shimakaze.BaseProtocol.Model;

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
            bool trim = (options.Value & 2) is not 0;
            bool removeEmpty = (options.Value & (int)StringSplitOptions.RemoveEmptyEntries) is not 0;
            StringSplitOptions baseOptions = trim ? StringSplitOptions.None : (StringSplitOptions)(options.Value & ~2);
            string[] result = Polyfill.Split(str, separator, baseOptions);
            if (!trim)
                return result;

            var trimmed = result.Select(x => x.Trim());
            return removeEmpty ? [.. trimmed.Where(x => x.Length is not 0)] : [.. trimmed];
        }

        public string[] Split(char separator, int count, StringSplitOptionsPolyfill options)
        {
            bool trim = (options.Value & 2) is not 0;
            bool removeEmpty = (options.Value & (int)StringSplitOptions.RemoveEmptyEntries) is not 0;
            StringSplitOptions baseOptions = trim ? StringSplitOptions.None : (StringSplitOptions)(options.Value & ~2);
            string[] result = Polyfill.Split(str, separator, count, baseOptions);
            if (!trim)
                return result;

            var trimmed = result.Select(x => x.Trim());
            return removeEmpty ? [.. trimmed.Where(x => x.Length is not 0)] : [.. trimmed];
        }

        public string[] Split(string separator, StringSplitOptionsPolyfill options)
        {
            bool trim = (options.Value & 2) is not 0;
            bool removeEmpty = (options.Value & (int)StringSplitOptions.RemoveEmptyEntries) is not 0;
            StringSplitOptions baseOptions = trim ? StringSplitOptions.None : (StringSplitOptions)(options.Value & ~2);
            string[] result = Polyfill.Split(str, separator, baseOptions);
            if (!trim)
                return result;

            var trimmed = result.Select(x => x.Trim());
            return removeEmpty ? [.. trimmed.Where(x => x.Length is not 0)] : [.. trimmed];
        }
    }
#endif
}