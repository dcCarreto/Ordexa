#:package DocumentFormat.OpenXml@3.5.1
// Generates the files the sandbox tests use: valid previews, broken files and a fake program folder.
// Usage: dotnet run fixtures.cs -- <output folder>
using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
using S = DocumentFormat.OpenXml.Spreadsheet;
using P = DocumentFormat.OpenXml.Presentation;
using A = DocumentFormat.OpenXml.Drawing;

var root = args[0];
var good = Directory.CreateDirectory(Path.Combine(root, "Good")).FullName;
var bad = Directory.CreateDirectory(Path.Combine(root, "Broken")).FullName;
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

// ---------- valid files (every preview type) ----------
File.WriteAllText(Path.Combine(good, "notas da reunião.txt"), "Reunião de planejamento\nAções: revisar orçamento.\n", Encoding.GetEncoding(1252));
File.WriteAllText(Path.Combine(good, "utf8-bom.txt"), "UTF-8 with BOM: café, 日本語\n", new UTF8Encoding(true));
File.WriteAllText(Path.Combine(good, "utf16.txt"), "UTF-16 LE: café, 日本語\n", Encoding.Unicode);
File.WriteAllText(Path.Combine(good, "readme.md"), "# Title\n\nSome **markdown** text.\n");
File.WriteAllText(Path.Combine(good, "data.csv"), "name,value\na,1\nb,2\n");
File.WriteAllText(Path.Combine(good, "big.txt"), string.Concat(Enumerable.Repeat("0123456789 lorem ipsum dolor sit amet\n", 150_000))); // ~5.7 MB, preview shows the first 1 MB

using (var doc = WordprocessingDocument.Create(Path.Combine(good, "report.docx"), WordprocessingDocumentType.Document))
{
    var main = doc.AddMainDocumentPart();
    main.Document = new W.Document(new W.Body(
        new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Heading1" }), new W.Run(new W.Text("Quarterly report"))),
        new W.Paragraph(new W.Run(new W.Text("Sales grew ") { Space = SpaceProcessingModeValues.Preserve }),
                        new W.Run(new W.RunProperties(new W.Bold()), new W.Text("12%")),
                        new W.Run(new W.Text(" this quarter.") { Space = SpaceProcessingModeValues.Preserve }))));
}
// A Word file with no body at all (valid package, nothing to show).
using (var doc = WordprocessingDocument.Create(Path.Combine(good, "blank.docx"), WordprocessingDocumentType.Document))
    doc.AddMainDocumentPart().Document = new W.Document(new W.Body());

WriteWorkbook(Path.Combine(good, "budget.xlsx"), ("Monthly", [["Item", "Cost"], ["Rent", "1200"], ["Food", "450"]]), ("Empty", []));
WriteWorkbook(Path.Combine(good, "wide.xlsx"), ("Wide", Enumerable.Range(0, 500).Select(r => Enumerable.Range(0, 100).Select(c => $"r{r}c{c}").ToArray()).ToArray()));
WritePresentation(Path.Combine(good, "slides.pptx"), [("Welcome", "Agenda for today"), ("Results", "We hit our goals")]);
WritePresentation(Path.Combine(good, "no-slides.pptx"), []);
WritePdf(Path.Combine(good, "manual.pdf"), ["Ordexa manual - page 1", "Page two"]);
WriteProtectedPdf(Path.Combine(good, "protected.pdf"), userPassword: "secret");
WriteDatesWorkbook(Path.Combine(good, "dates.xlsx"));
WriteWav(Path.Combine(good, "tone.wav"), seconds: 2);
// OpenDocument (LibreOffice), SVG, RTF (through the Windows Search reader)
WriteOdf(Path.Combine(good, "letter.odt"), "text",
    "<office:text><text:h>Letter title</text:h><text:p>Dear<text:s text:c=\"2\"/>friend,<text:tab/>thanks.</text:p></office:text>");
WriteOdf(Path.Combine(good, "sheet.ods"), "spreadsheet",
    "<office:spreadsheet><table:table table:name=\"Costs\">"
    + "<table:table-row><table:table-cell><text:p>Item</text:p></table:table-cell><table:table-cell><text:p>Cost</text:p></table:table-cell>"
    + "<table:table-cell table:number-columns-repeated=\"16382\"/></table:table-row>"
    + "<table:table-row><table:table-cell><text:p>Rent</text:p></table:table-cell><table:table-cell office:value-type=\"float\" office:value=\"1200\"><text:p>1200</text:p></table:table-cell></table:table-row>"
    + "<table:table-row table:number-rows-repeated=\"1048574\"><table:table-cell table:number-columns-repeated=\"16384\"/></table:table-row>"
    + "</table:table></office:spreadsheet>");
WriteOdf(Path.Combine(good, "deck.odp"), "presentation",
    "<office:presentation><draw:page><draw:frame><draw:text-box><text:p>Opening slide</text:p></draw:text-box></draw:frame></draw:page>"
    + "<draw:page><draw:frame><draw:text-box><text:p>Closing slide</text:p></draw:text-box></draw:frame></draw:page></office:presentation>");
// A red picture that also tries to run a script and load something from the internet: only the red must show.
File.WriteAllText(Path.Combine(good, "logo.svg"),
    "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"300\" viewBox=\"0 0 400 300\"><rect width=\"400\" height=\"300\" fill=\"#FF0000\"/>"
    + "<script>document.documentElement.style.display='none'</script><image href=\"http://example.invalid/x.png\" width=\"10\" height=\"10\"/></svg>");
File.WriteAllText(Path.Combine(good, "note.rtf"), @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0\fs24 Hello from RTF\par Second line\par}");

// ---------- broken files (must never crash the preview) ----------
foreach (var ext in new[] { ".txt", ".docx", ".xlsx", ".pptx", ".pdf", ".png", ".jpg", ".wav", ".mp4" })
    File.WriteAllBytes(Path.Combine(bad, "empty" + ext), []);
var junk = new byte[64 * 1024];
new Random(42).NextBytes(junk);
foreach (var ext in new[] { ".docx", ".xlsx", ".pptx", ".pdf", ".png", ".jpg", ".gif", ".mp3", ".mp4" })
    File.WriteAllBytes(Path.Combine(bad, "random-bytes" + ext), junk);
File.WriteAllBytes(Path.Combine(bad, "binary.txt"), junk);
foreach (var ext in new[] { ".doc", ".xls", ".odt", ".ods", ".svg" })
    File.WriteAllBytes(Path.Combine(bad, "random-bytes" + ext), junk);
File.WriteAllText(Path.Combine(bad, "text-named.png"), "this is not an image");
File.WriteAllText(Path.Combine(bad, "text-named.pdf"), "%PDF-1.4 truncated");
// Valid zip that is not an Office document.
using (var zip = ZipFile.Open(Path.Combine(bad, "zip-not-office.docx"), ZipArchiveMode.Create))
    using (var w = new StreamWriter(zip.CreateEntry("hello.txt").Open())) w.Write("hi");
// Office package with the main part missing.
File.Copy(Path.Combine(good, "budget.xlsx"), Path.Combine(bad, "no-workbook.xlsx"));
using (var zip = ZipFile.Open(Path.Combine(bad, "no-workbook.xlsx"), ZipArchiveMode.Update))
    zip.GetEntry("xl/workbook.xml")?.Delete();
// Truncated copies of valid files.
foreach (var name in new[] { "report.docx", "manual.pdf", "tone.wav" })
{
    var bytes = File.ReadAllBytes(Path.Combine(good, name));
    File.WriteAllBytes(Path.Combine(bad, "truncated-" + name), bytes[..(bytes.Length / 2)]);
}

// ---------- a program folder and things the filter must hide ----------
var game = Directory.CreateDirectory(Path.Combine(root, "Game")).FullName;
File.WriteAllText(Path.Combine(game, "game.exe"), "MZ");
File.WriteAllText(Path.Combine(game, "engine.dll"), "MZ");
File.WriteAllText(Path.Combine(game, "config.json"), "{}");
File.WriteAllText(Path.Combine(game, "save.dat"), "save");
File.Copy(Path.Combine(good, "tone.wav"), Path.Combine(game, "soundtrack.wav"));
Directory.CreateDirectory(Path.Combine(game, "Screenshots"));
File.Copy(Path.Combine(good, "manual.pdf"), Path.Combine(game, "Screenshots", "manual-copy.pdf"));
var hidden = Directory.CreateDirectory(Path.Combine(root, "Hidden")).FullName;
foreach (var name in new[] { "library.dll", "driver.sys", "desktop.ini", "Thumbs.db", "shortcut.lnk", "download.crdownload", "partial.part", "temp.tmp" })
    File.WriteAllText(Path.Combine(hidden, name), "x");
File.WriteAllText(Path.Combine(hidden, "visible-setup.exe"), "MZ"); // installers are allowed
foreach (var dir in new[] { "node_modules", ".git", "__pycache__" })
    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(hidden, dir)).FullName, "inside.txt"), "x");

Console.WriteLine("fixtures ready: " + root);

// ---------- writers ----------
static void WriteWorkbook(string path, params (string Name, string[][] Rows)[] sheetsData)
{
    using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
    var wb = doc.AddWorkbookPart();
    wb.Workbook = new S.Workbook();
    var sheets = wb.Workbook.AppendChild(new S.Sheets());
    uint id = 1;
    foreach (var (name, data) in sheetsData)
    {
        var ws = wb.AddNewPart<WorksheetPart>();
        var rows = data.Select((r, i) => new S.Row(r.Select((v, j) => new S.Cell
        {
            CellReference = $"{Column(j)}{i + 1}",
            DataType = S.CellValues.InlineString,
            InlineString = new S.InlineString(new S.Text(v)),
        })) { RowIndex = (uint)(i + 1) });
        ws.Worksheet = new S.Worksheet(new S.SheetData(rows));
        sheets.Append(new S.Sheet { Id = wb.GetIdOfPart(ws), SheetId = id++, Name = name });
    }
    static string Column(int j) => j < 26 ? ((char)('A' + j)).ToString() : Column(j / 26 - 1) + (char)('A' + j % 26);
}

static void WritePresentation(string path, (string Title, string Body)[] slides)
{
    using var doc = PresentationDocument.Create(path, PresentationDocumentType.Presentation);
    var pres = doc.AddPresentationPart();
    pres.Presentation = new P.Presentation();
    var master = pres.AddNewPart<SlideMasterPart>();
    var layout = master.AddNewPart<SlideLayoutPart>();
    layout.SlideLayout = new P.SlideLayout(new P.CommonSlideData(new P.ShapeTree(GroupProps(), new P.GroupShapeProperties())));
    master.AddNewPart<ThemePart>().Theme = new A.Theme { Name = "t" };
    master.SlideMaster = new P.SlideMaster(new P.CommonSlideData(new P.ShapeTree(GroupProps(), new P.GroupShapeProperties())),
        new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2147483649U, RelationshipId = master.GetIdOfPart(layout) }));
    pres.Presentation.SlideMasterIdList = new P.SlideMasterIdList(new P.SlideMasterId { Id = 2147483648U, RelationshipId = pres.GetIdOfPart(master) });
    var ids = new P.SlideIdList();
    uint id = 256;
    foreach (var (title, body) in slides)
    {
        var slide = pres.AddNewPart<SlidePart>();
        slide.AddPart(layout);
        slide.Slide = new P.Slide(new P.CommonSlideData(new P.ShapeTree(GroupProps(), new P.GroupShapeProperties(),
            new P.Shape(
                new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 2, Name = "Text" }, new P.NonVisualShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
                new P.ShapeProperties(),
                new P.TextBody(new A.BodyProperties(), new A.Paragraph(new A.Run(new A.Text(title))), new A.Paragraph(new A.Run(new A.Text(body))))))));
        ids.Append(new P.SlideId { Id = id++, RelationshipId = pres.GetIdOfPart(slide) });
    }
    pres.Presentation.SlideIdList = ids;
    pres.Presentation.SlideSize = new P.SlideSize { Cx = 9144000, Cy = 6858000 };
    pres.Presentation.NotesSize = new P.NotesSize { Cx = 6858000, Cy = 9144000 };

    static P.NonVisualGroupShapeProperties GroupProps() => new(new P.NonVisualDrawingProperties { Id = 1, Name = "" },
        new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties());
}

static void WritePdf(string path, string[] pages)
{
    // Objects: 1 catalog, 2 pages, 3 font, then (page, content) pairs; offsets computed so the xref table is valid.
    var objects = new List<string>
    {
        "<< /Type /Catalog /Pages 2 0 R >>",
        $"<< /Type /Pages /Kids [{string.Join(" ", pages.Select((_, i) => $"{4 + i * 2} 0 R"))}] /Count {pages.Length} >>",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    };
    for (var i = 0; i < pages.Length; i++)
    {
        objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + i * 2} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
        var s = $"BT /F1 28 Tf 72 700 Td ({pages[i]}) Tj ET";
        objects.Add($"<< /Length {s.Length} >>\nstream\n{s}\nendstream");
    }
    var sb = new StringBuilder("%PDF-1.4\n");
    var offsets = new List<int>();
    for (var i = 0; i < objects.Count; i++)
    {
        offsets.Add(sb.Length);
        sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
    }
    var xref = sb.Length;
    sb.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
    foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
    sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
}

// A one-page PDF that needs a password to open (standard security handler, revision 2, 40-bit RC4).
// The page has no content stream, so nothing besides the /O and /U entries has to be encrypted.
static void WriteProtectedPdf(string path, string userPassword)
{
    byte[] padding = [0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
                      0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A];
    byte[] Pad(string password) => [.. Encoding.ASCII.GetBytes(password).Take(32), .. padding.Take(32 - Math.Min(32, password.Length))];
    static byte[] Rc4(byte[] key, byte[] data)
    {
        var s = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        for (int i = 0, j = 0; i < 256; i++) { j = (j + s[i] + key[i % key.Length]) & 255; (s[i], s[j]) = (s[j], s[i]); }
        var output = new byte[data.Length];
        for (int k = 0, i = 0, j = 0; k < data.Length; k++)
        {
            i = (i + 1) & 255; j = (j + s[i]) & 255; (s[i], s[j]) = (s[j], s[i]);
            output[k] = (byte)(data[k] ^ s[(s[i] + s[j]) & 255]);
        }
        return output;
    }
    const int permissions = -44;
    var id = Enumerable.Range(0, 16).Select(i => (byte)(i * 7 + 3)).ToArray();
    var ownerKey = System.Security.Cryptography.MD5.HashData(Pad("owner-" + userPassword))[..5];
    var o = Rc4(ownerKey, Pad(userPassword));
    var key = System.Security.Cryptography.MD5.HashData([.. Pad(userPassword), .. o, .. BitConverter.GetBytes(permissions), .. id])[..5];
    var u = Rc4(key, padding);
    var objects = new[]
    {
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        $"<< /Filter /Standard /V 1 /R 2 /O <{Convert.ToHexString(o)}> /U <{Convert.ToHexString(u)}> /P {permissions} >>",
    };
    var sb = new StringBuilder("%PDF-1.4\n");
    var offsets = new List<int>();
    for (var i = 0; i < objects.Length; i++)
    {
        offsets.Add(sb.Length);
        sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
    }
    var xref = sb.Length;
    sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
    foreach (var offset in offsets) sb.Append($"{offset:D10} 00000 n \n");
    var hexId = Convert.ToHexString(id);
    sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R /Encrypt 4 0 R /ID [<{hexId}> <{hexId}>] >>\nstartxref\n{xref}\n%%EOF\n");
    File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
}

// Dates are stored as day numbers with a date number format (style 1 = built-in format 14); B2 is a TRUE/FALSE cell.
static void WriteDatesWorkbook(string path)
{
    using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
    var wb = doc.AddWorkbookPart();
    wb.Workbook = new S.Workbook();
    wb.AddNewPart<WorkbookStylesPart>().Stylesheet = new S.Stylesheet(
        new S.CellFormats(new S.CellFormat(), new S.CellFormat { NumberFormatId = 14, ApplyNumberFormat = true }));
    var ws = wb.AddNewPart<WorksheetPart>();
    ws.Worksheet = new S.Worksheet(new S.SheetData(
        new S.Row(new S.Cell { CellReference = "A1", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("When")) },
                  new S.Cell { CellReference = "B1", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("Paid")) }) { RowIndex = 1 },
        new S.Row(new S.Cell { CellReference = "A2", StyleIndex = 1, CellValue = new S.CellValue("45000") },
                  new S.Cell { CellReference = "B2", DataType = S.CellValues.Boolean, CellValue = new S.CellValue("1") },
                  new S.Cell { CellReference = "C2", CellValue = new S.CellValue("45000") }) { RowIndex = 2 }));
    wb.Workbook.AppendChild(new S.Sheets(new S.Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = "Payments" }));
}

// An OpenDocument file: a ZIP whose "mimetype" comes first and uncompressed, and the content in content.xml.
static void WriteOdf(string path, string kind, string body)
{
    const string Ns = "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
        + "xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
    File.Delete(path);
    using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
    using (var w = new StreamWriter(zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open()))
        w.Write("application/vnd.oasis.opendocument." + kind);
    using (var w = new StreamWriter(zip.CreateEntry("content.xml").Open()))
        w.Write($"<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content {Ns} office:version=\"1.3\"><office:body>{body}</office:body></office:document-content>");
}

static void WriteWav(string path, int seconds)
{
    const int rate = 22050;
    var samples = rate * seconds;
    using var w = new BinaryWriter(File.Create(path));
    w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
    w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(samples * 2);
    for (var i = 0; i < samples; i++) w.Write((short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000));
}
