using System.Text;

namespace Ordexa.Core.Tests;

public sealed class TextDecoderTests
{
    private const string Sample = "Ações: café, 日本語";

    static TextDecoderTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Fact]
    public void Byte_order_marks_pick_the_encoding()
    {
        Assert.Equal(Sample, TextDecoder.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Sample)]));
        Assert.Equal(Sample, TextDecoder.Decode([.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Sample)]));
        Assert.Equal(Sample, TextDecoder.Decode([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Sample)]));
    }

    [Fact]
    public void Utf8_cut_in_the_middle_of_a_character_stays_utf8()
    {
        var bytes = Encoding.UTF8.GetBytes(Sample);
        Assert.Equal(Sample[..^1], TextDecoder.Decode(bytes[..^1])); // last CJK char (3 bytes) cut after 2 bytes
        Assert.Equal("", TextDecoder.Decode([]));
    }

    [Fact]
    public void Legacy_ansi_text_falls_back_to_1252()
    {
        Assert.Equal("Reunião", TextDecoder.Decode(Encoding.GetEncoding(1252).GetBytes("Reunião")));
    }
}
