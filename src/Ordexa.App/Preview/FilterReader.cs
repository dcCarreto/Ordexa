using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Ordexa.App;

/// <summary>
/// Text of old Office files (.doc, .xls, .ppt) and .rtf through the same reader Windows Search uses (an "IFilter").
/// Windows has one for these formats; Office or LibreOffice may add better ones. Text only, no layout.
/// </summary>
internal static class FilterReader
{
    /// <summary>The file's text (up to <paramref name="maxChars"/>), or null when Windows has no reader for this type.</summary>
    /// <exception cref="InvalidDataException">The reader exists but cannot read this file (damaged, not really this format).</exception>
    public static string? ReadText(string path, int maxChars)
    {
        if (LoadIFilter(path, IntPtr.Zero, out var filter) != 0 || filter is null)
            return null;
        try
        {
            const int CanonParagraphs = 1, HardLineBreaks = 2, CanonSpaces = 8, ApplyIndexAttributes = 16;
            if (filter.Init(CanonParagraphs | HardLineBreaks | CanonSpaces | ApplyIndexAttributes, 0, IntPtr.Zero, out _) is var init and not 0)
                throw new InvalidDataException($"The reader refused the file (0x{init:X8})."); // shown as "may be damaged"

            const int EndOfChunks = unchecked((int)0x80041700), LastText = 0x00041709;
            const int ChunkText = 1;
            var text = new StringBuilder();
            var buffer = new char[4096];
            while (text.Length < maxChars && filter.GetChunk(out var chunk) is var result && result != EndOfChunks)
            {
                if (result != 0)
                    break; // damaged file or a reader error: show what was read so far
                if ((chunk.flags & ChunkText) == 0)
                    continue;
                if (chunk.breakType != 0 && text.Length > 0)
                    text.Append('\n'); // a new paragraph, sentence, page…
                while (text.Length < maxChars)
                {
                    var count = (uint)buffer.Length;
                    var status = filter.GetText(ref count, buffer);
                    if (status is not (0 or LastText))
                        break; // no more text in this chunk, or an error
                    text.Append(buffer, 0, (int)Math.Min(count, (uint)buffer.Length));
                    if (status == LastText)
                        break;
                }
            }
            return text.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        }
        finally
        {
            Marshal.ReleaseComObject(filter);
        }
    }

    [DllImport("query.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadIFilter(string path, IntPtr outer, out IFilter? filter);

    [StructLayout(LayoutKind.Sequential)]
    private struct FullPropSpec
    {
        public Guid guidPropSet;
        public uint ulKind;
        public IntPtr propIdOrName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StatChunk
    {
        public uint idChunk;
        public int breakType;
        public int flags;
        public uint locale;
        public FullPropSpec attribute;
        public uint idChunkSource;
        public uint cwcStartSource;
        public uint cwcLenSource;
    }

    [ComImport, Guid("89BCB740-6119-101A-BCB7-00DD010655AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFilter
    {
        [PreserveSig] int Init(int flags, int attributeCount, IntPtr attributes, out int result);
        [PreserveSig] int GetChunk(out StatChunk chunk);
        [PreserveSig] int GetText(ref uint count, [Out, MarshalAs(UnmanagedType.LPArray)] char[] buffer);
        [PreserveSig] int GetValue(out IntPtr value);
        [PreserveSig] int BindRegion(IntPtr region, ref Guid riid, out IntPtr unknown);
    }
}
