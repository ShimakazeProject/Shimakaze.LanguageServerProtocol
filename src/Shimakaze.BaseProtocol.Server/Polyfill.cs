#if NETSTANDARD
using System.Buffers;
using System.Text;

internal static class Polyfill
{
    public static string GetString(this Encoding encoding, in ReadOnlySequence<byte> bytes)
        => encoding.GetString(bytes.ToArray());
}
#endif