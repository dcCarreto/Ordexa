using System.Globalization;

namespace Ordexa.Core.Tests;

/// <summary>Rules, duplicates, several transfers as one operation, translated messages.</summary>
public sealed class OrganizeTests : IDisposable
{
    // Not under %TEMP%: that is inside AppData, which the critical-path guard refuses to touch.
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OrdexaTests", Guid.NewGuid().ToString("N"));

    public OrganizeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        // Fails while another test class running in parallel still has its folder there: it removes the parent then
        try { Directory.Delete(Path.GetDirectoryName(_root)!); } catch (IOException) { }
    }

    private string P(string relative) => Path.Combine(_root, relative);

    private FileItem Touch(string relative, string content = "x", DateTime? modified = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(relative))!);
        File.WriteAllText(P(relative), content);
        if (modified is { } m)
            File.SetLastWriteTime(P(relative), m);
        return FileItem.From(new FileInfo(P(relative)));
    }

    [Theory]
    [InlineData("pdf", ".pdf")]
    [InlineData(".PDF, .docx", ".pdf|.docx")]
    [InlineData("*.pdf; *.txt", ".pdf|.txt")]
    [InlineData("  ,; ", "")]
    public void Extensions_are_read_the_way_people_type_them(string typed, string expected) =>
        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase),
            SortingRule.ExtensionList(typed), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Rules_match_kind_extension_and_folder_and_the_first_one_wins()
    {
        var pdf = Touch(@"Downloads\bill.pdf");
        var deepPdf = Touch(@"Downloads\old\manual.PDF");
        var desktopPdf = Touch(@"Desktop\notes.pdf");
        var photo = Touch(@"Downloads\cat.jpg");
        var sortedPdf = Touch(@"Docs\PDF\already.pdf");
        var rules = new List<SortingRule>
        {
            new(null, "pdf", P("Downloads"), P(@"Docs\PDF")),
            new(FileCategory.Images, null, null, P("Pictures")),
            new(null, ".pdf .jpg", null, P("Everything else")), // only gets what the rules above leave
        };

        var plan = SortingRule.Plan(rules, [pdf, deepPdf, desktopPdf, photo, sortedPdf])
            .ToDictionary(p => p.Folder, p => p.Files.Select(f => f.Name).Order().ToArray());

        Assert.Equal(["bill.pdf", "manual.PDF"], plan[P(@"Docs\PDF")]);
        Assert.Equal(["cat.jpg"], plan[P("Pictures")]);
        // already.pdf sits in the first rule's destination, so that rule leaves it; the catch-all third rule takes it
        Assert.Equal(["already.pdf", "notes.pdf"], plan[P("Everything else")]);
    }

    [Fact]
    public void A_file_already_in_its_rule_destination_stays_put()
    {
        var sorted = Touch(@"Docs\PDF\already.pdf");
        Assert.Empty(SortingRule.Plan([new(null, "pdf", null, P(@"Docs\PDF"))], [sorted]));
    }

    [Fact]
    public void Hand_edited_rules_that_cannot_work_are_ignored()
    {
        var file = Touch(@"Downloads\bill.pdf");
        SortingRule[] broken =
        [
            new(null, "pdf", null, null!),               // no destination
            new(null, "pdf", null, "relative\\folder"),  // not a full path
            new((FileCategory)99, null, null, P("X")),  // unknown kind
            new(null, "pdf", "Downloads", P("X")),       // relative source folder
        ];
        Assert.All(broken, r => Assert.False(r.IsUsable()));
        Assert.Empty(SortingRule.Plan(broken, [file]));
    }

    [Fact]
    public void Duplicates_need_the_same_content_not_only_the_same_size_and_the_oldest_copy_is_kept()
    {
        var original = Touch(@"Photos\cat.jpg", "same bytes", new DateTime(2020, 1, 1));
        var copy = Touch(@"Downloads\cat (1).jpg", "same bytes", new DateTime(2024, 1, 1));
        var sameName = Touch(@"Desktop\cat.jpg", "same bytes", new DateTime(2020, 1, 1)); // as old as the original, longer path
        var sameSizeOther = Touch(@"Downloads\dog.jpg", "diff bytes");
        var empty1 = Touch("empty1.txt", "");
        var empty2 = Touch("empty2.txt", "");

        var groups = Duplicates.Find([original, copy, sameName, sameSizeOther, empty1, empty2]);

        var group = Assert.Single(groups);
        Assert.Equal(new[] { copy.FullPath, sameName.FullPath, original.FullPath }.Order(), group.Select(f => f.FullPath).Order());
        Assert.Equal(original.FullPath, Duplicates.Keeper(group).FullPath);
    }

    [Fact]
    public void Duplicate_hashes_are_reused_until_the_file_changes()
    {
        var a = Touch("a.txt", "12345");
        var b = Touch("b.txt", "12345");
        var cache = new Dictionary<FileItem, string>();
        Assert.Single(Duplicates.Find([a, b], cache));
        Assert.Equal(2, cache.Count);

        File.WriteAllText(b.FullPath, "54321"); // same size, new content
        var changed = FileItem.From(new FileInfo(b.FullPath)) with { LastModified = b.LastModified.AddSeconds(1) };
        Assert.Empty(Duplicates.Find([a, changed], cache));
    }

    [Fact]
    public void Several_folders_in_one_operation_are_undone_together()
    {
        var a = Touch(@"in\a.pdf").FullPath;
        var b = Touch(@"in\b.jpg").FullPath;
        var c = Touch(@"in\c.jpg").FullPath;
        var reports = new List<double>();

        var result = FileOperations.TransferMany(
            [(P(@"2024\01"), [a]), (P(@"2024\02"), [b, c])], copy: false, _ => ConflictChoice.Skip, new SyncProgress(reports.Add));

        Assert.Empty(result.Errors);
        Assert.Equal(3, result.Done.Count);
        Assert.True(File.Exists(P(@"2024\01\a.pdf")) && File.Exists(P(@"2024\02\c.jpg")));
        Assert.Equal(3, reports.Max()); // the second folder's files count after the first one's

        var undo = FileOperations.Undo(new OperationBatch("sort", DateTime.Now, result.Done));
        Assert.Empty(undo.Errors);
        Assert.True(File.Exists(a) && File.Exists(b) && File.Exists(c));
    }

    [Fact]
    public void Messages_follow_the_app_language()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("pt-BR");
            Assert.Equal("O nome está vazio.", BatchRenamer.Validate(".txt"));
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            Assert.Equal("Name is empty.", BatchRenamer.Validate(".txt"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
