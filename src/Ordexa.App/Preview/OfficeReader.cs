using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using A = DocumentFormat.OpenXml.Drawing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Ordexa.App;

/// <summary>
/// Extracts simplified content from Office Open XML and OpenDocument files, without Office or LibreOffice installed.
/// Shows content, not exact layout.
/// </summary>
internal static class OfficeReader
{
    public sealed record TextRun(string Text, bool Bold, bool Italic);
    public sealed record Block(bool Heading, IReadOnlyList<TextRun> Runs);

    private const int MaxParagraphs = 3000, MaxRows = 300, MaxColumns = 60;

    public static IReadOnlyList<Block> ReadWord(byte[] bytes)
    {
        using var doc = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null)
            return [];

        // shortcut: headings detected by style id ("Heading1", "Title"); localized style ids show as normal text.
        return body.Descendants<W.Paragraph>().Take(MaxParagraphs).Select(p =>
        {
            var style = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
            var heading = style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) || style.Equals("Title", StringComparison.OrdinalIgnoreCase);
            var runs = p.Descendants<W.Run>()
                .Select(r => new TextRun(
                    string.Concat(r.Descendants<W.Text>().Select(t => t.Text)),
                    r.RunProperties?.Bold is { } b && (b.Val is null || b.Val.Value),
                    r.RunProperties?.Italic is { } i && (i.Val is null || i.Val.Value)))
                .Where(r => r.Text.Length > 0)
                .ToList();
            return new Block(heading, runs);
        }).Where(b => b.Runs.Count > 0).ToList();
    }

    public static IReadOnlyList<Block> ReadPowerPoint(byte[] bytes)
    {
        using var doc = PresentationDocument.Open(new MemoryStream(bytes), false);
        var part = doc.PresentationPart;
        var ids = part?.Presentation?.SlideIdList?.Elements<DocumentFormat.OpenXml.Presentation.SlideId>();
        if (part is null || ids is null)
            return [];

        var blocks = new List<Block>();
        var number = 0;
        foreach (var id in ids)
        {
            number++;
            if (id.RelationshipId?.Value is not { } rel || part.GetPartById(rel) is not SlidePart slide)
                continue;
            blocks.Add(new Block(true, [new TextRun(L.Format("Preview_Slide", number), false, false)]));
            blocks.AddRange(slide.Slide?.Descendants<A.Paragraph>()
                .Select(p => string.Concat(p.Descendants<A.Text>().Select(t => t.Text)))
                .Where(t => t.Length > 0)
                .Select(t => new Block(false, [new TextRun(t, false, false)])) ?? []);
        }
        return blocks;
    }

    public static IReadOnlyList<(string Name, DataTable Table)> ReadExcel(byte[] bytes)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var workbook = doc.WorkbookPart;
        if (workbook?.Workbook?.Sheets is null)
            return [];

        var shared = workbook.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(s => s.InnerText).ToArray() ?? [];
        var dateStyles = DateStyles(workbook);
        var result = new List<(string, DataTable)>();

        foreach (var sheet in workbook.Workbook.Sheets.Elements<Sheet>())
        {
            if (sheet.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part)
                continue;

            var table = new DataTable();
            foreach (var row in part.Worksheet?.Descendants<Row>().Take(MaxRows) ?? [])
            {
                var values = new Dictionary<int, string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var column = ColumnIndex(cell.CellReference?.Value);
                    if (column >= MaxColumns)
                        continue;
                    var raw = cell.CellValue?.Text ?? cell.InlineString?.InnerText ?? "";
                    values[column] = cell.DataType?.Value switch
                    {
                        { } t when t == CellValues.SharedString => int.TryParse(raw, out var s) && s < shared.Length ? shared[s] : raw,
                        { } t when t == CellValues.Boolean => raw == "1" ? "TRUE" : "FALSE",
                        // Excel keeps dates as day numbers (45231); the cell's number format says it is a date.
                        var t when (t is null || t == CellValues.Number) && cell.StyleIndex?.Value is { } style && dateStyles.Contains(style)
                                  && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 0 and < 2958466 =>
                            DateTime.FromOADate(serial).ToString(serial % 1 == 0 ? "d" : "g", CultureInfo.CurrentCulture),
                        _ => raw,
                    };
                }
                if (values.Count == 0)
                    continue;
                while (table.Columns.Count <= values.Keys.Max())
                    table.Columns.Add(ColumnName(table.Columns.Count));
                var dataRow = table.NewRow();
                foreach (var (column, value) in values)
                    dataRow[column] = value;
                table.Rows.Add(dataRow);
            }
            result.Add((sheet.Name?.Value ?? "", table));
        }
        return result;
    }

    // Cell styles (by index) whose number format shows a date or time: Excel's built-in date formats 14-22 and 45-47,
    // or a custom format with d/m/y/h/s outside quotes and [brackets] ("dd/mm/yyyy", "[$-409]mmm-yy").
    private static HashSet<uint> DateStyles(WorkbookPart workbook)
    {
        var stylesheet = workbook.WorkbookStylesPart?.Stylesheet;
        var customDates = stylesheet?.NumberingFormats?.Elements<NumberingFormat>()
            .Where(f => f.NumberFormatId?.Value is not null && IsDateFormat(f.FormatCode?.Value))
            .Select(f => f.NumberFormatId!.Value).ToHashSet() ?? [];
        return stylesheet?.CellFormats?.Elements<CellFormat>()
            .Select((format, index) => (Id: format.NumberFormatId?.Value, Index: (uint)index))
            .Where(f => f.Id is { } id && (id is >= 14 and <= 22 or >= 45 and <= 47 || customDates.Contains(id)))
            .Select(f => f.Index).ToHashSet() ?? [];
    }

    private static bool IsDateFormat(string? code) =>
        code is not null && Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "").IndexOfAny(['d', 'm', 'y', 'h', 's', 'D', 'M', 'Y', 'H', 'S']) >= 0;

    // "C12" → 2
    private static int ColumnIndex(string? reference)
    {
        var index = 0;
        foreach (var ch in reference ?? "A")
        {
            if (!char.IsLetter(ch))
                break;
            index = index * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return Math.Max(0, index - 1);
    }

    // 2 → "C", 27 → "AB"
    private static string ColumnName(int index)
    {
        var name = "";
        for (index++; index > 0; index = (index - 1) / 26)
            name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }

    // ---------- OpenDocument (LibreOffice): a ZIP with the content in content.xml ----------

    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace OdfText = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    /// <summary>.odt: headings and paragraphs, in order.</summary>
    public static IReadOnlyList<Block> ReadOdfText(byte[] bytes) =>
        OdfContent(bytes).Descendants(Office + "text").FirstOrDefault()?
            .Descendants().Where(e => e.Name == OdfText + "h" || e.Name == OdfText + "p").Take(MaxParagraphs)
            .Select(e => new Block(e.Name == OdfText + "h", [new TextRun(Inline(e), false, false)]))
            .Where(b => b.Runs[0].Text.Trim().Length > 0).ToList() ?? [];

    /// <summary>.odp: the text of each slide under a "Slide n" heading.</summary>
    public static IReadOnlyList<Block> ReadOdfPresentation(byte[] bytes)
    {
        var blocks = new List<Block>();
        var number = 0;
        foreach (var page in OdfContent(bytes).Descendants(Draw + "page"))
        {
            blocks.Add(new Block(true, [new TextRun(L.Format("Preview_Slide", ++number), false, false)]));
            blocks.AddRange(page.Descendants(OdfText + "p").Select(Inline).Where(t => t.Trim().Length > 0)
                .Select(t => new Block(false, [new TextRun(t, false, false)])));
        }
        return blocks;
    }

    /// <summary>.ods: each sheet as a table (first rows and columns only, like .xlsx).</summary>
    public static IReadOnlyList<(string Name, DataTable Table)> ReadOdfSpreadsheet(byte[] bytes)
    {
        var result = new List<(string, DataTable)>();
        foreach (var sheet in OdfContent(bytes).Descendants(Table + "table"))
        {
            var table = new DataTable();
            foreach (var row in sheet.Descendants(Table + "table-row"))
            {
                var values = new List<string>();
                foreach (var cell in row.Elements().Where(e => e.Name == Table + "table-cell" || e.Name == Table + "covered-table-cell"))
                {
                    // "number-columns-repeated" can say 16,000 empty cells: expand only up to the columns shown
                    var repeat = Math.Clamp((int?)cell.Attribute(Table + "number-columns-repeated") ?? 1, 1, MaxColumns);
                    var value = cell.Attribute(Office + "value-type")?.Value switch
                    {
                        "boolean" => (bool?)cell.Attribute(Office + "boolean-value") == true ? "TRUE" : "FALSE",
                        _ => string.Join("\n", cell.Elements(OdfText + "p").Select(Inline)),
                    };
                    for (var i = 0; i < repeat && values.Count < MaxColumns; i++)
                        values.Add(value);
                }
                while (values.Count > 0 && values[^1].Length == 0)
                    values.RemoveAt(values.Count - 1);
                if (values.Count == 0)
                    continue; // empty rows, often "repeated" a million times at the end of a sheet
                var rows = Math.Clamp((int?)row.Attribute(Table + "number-rows-repeated") ?? 1, 1, MaxRows);
                while (table.Columns.Count < values.Count)
                    table.Columns.Add(ColumnName(table.Columns.Count));
                for (var r = 0; r < rows && table.Rows.Count < MaxRows; r++)
                    table.Rows.Add([.. values]);
                if (table.Rows.Count >= MaxRows)
                    break;
            }
            result.Add(((string?)sheet.Attribute(Table + "name") ?? "", table));
        }
        return result;
    }

    private static XDocument OdfContent(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("content.xml missing");
        if (entry.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("content.xml too large"); // a tiny file that unpacks to gigabytes
        using var stream = entry.Open();
        // No DTDs: an OpenDocument file has none, and entity tricks could blow up memory.
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    // Paragraph text with OpenDocument's spacing elements: <text:s text:c="3"/> spaces, tabs, line breaks.
    private static string Inline(XElement paragraph)
    {
        var text = new StringBuilder();
        foreach (var node in paragraph.DescendantNodes())
        {
            if (node is XText t)
                text.Append(t.Value);
            else if (node is XElement e && e.Name == OdfText + "s")
                text.Append(' ', Math.Clamp((int?)e.Attribute(OdfText + "c") ?? 1, 1, 1000));
            else if (node is XElement tab && tab.Name == OdfText + "tab")
                text.Append('\t');
            else if (node is XElement br && br.Name == OdfText + "line-break")
                text.Append('\n');
        }
        return text.ToString();
    }
}
