using System.Text;

namespace Ordexa.Core;

/// <summary>Turns the first bytes of a text file into readable text for the preview.</summary>
public static class TextDecoder
{
    static TextDecoder() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>
    /// Byte order mark first (UTF-8, UTF-16 LE/BE), then strict UTF-8, then the legacy Windows "ANSI" code page.
    /// <paramref name="bytes"/> may be cut anywhere (preview limit): a half character at the end is dropped.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..])
            return Encoding.Unicode.GetString(bytes, 2, (bytes.Length - 2) & ~1);
        if (bytes is [0xFE, 0xFF, ..])
            return Encoding.BigEndianUnicode.GetString(bytes, 2, (bytes.Length - 2) & ~1);

        var start = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
        try
        {
            // flush: false keeps an incomplete trailing sequence pending instead of treating it as invalid.
            var decoder = new UTF8Encoding(false, throwOnInvalidBytes: true).GetDecoder();
            var chars = new char[bytes.Length];
            var count = decoder.GetChars(bytes, start, bytes.Length - start, chars, 0, flush: false);
            return new string(chars, 0, count);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }
}
