namespace Ordexa.Core.Tests;

public sealed class SafetyAndScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "OrdexaTests", Guid.NewGuid().ToString("N"));
    private readonly string _blocked;
    private readonly SafetyFilter _filter;

    public SafetyAndScannerTests()
    {
        Directory.CreateDirectory(_root);
        _blocked = Path.Combine(_root, "FakeWindows");
        _filter = new SafetyFilter([_blocked], @"C:\");
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private string Touch(string relative)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    private string[] ScanNames(params string[] folders) =>
        FileScanner.Scan(folders.Length > 0 ? folders : [_root], _filter)
                   .Select(f => Path.GetRelativePath(_root, f.FullPath))
                   .Order()
                   .ToArray();

    [Theory]
    [InlineData("report.DOCX", FileCategory.Documents)]
    [InlineData("photo.jpeg", FileCategory.Images)]
    [InlineData("setup.msi", FileCategory.Installers)]
    [InlineData("song.flac", FileCategory.Audio)]
    [InlineData("clip.M4V", FileCategory.Video)]
    [InlineData("voice.opus", FileCategory.Audio)]
    [InlineData("photo.jfif", FileCategory.Images)]
    [InlineData("raw.dng", FileCategory.Images)]
    [InlineData("disk.iso", FileCategory.Archives)]
    [InlineData("app.msix", FileCategory.Installers)]
    [InlineData("macro.xlsm", FileCategory.Spreadsheets)]
    [InlineData("unknown.xyz", FileCategory.Other)]
    [InlineData("noextension", FileCategory.Other)]
    public void Categorizes_by_extension_ignoring_case(string name, FileCategory expected) =>
        Assert.Equal(expected, FileCategorizer.FromExtension(Path.GetExtension(name)));

    [Fact]
    public void Protected_locations_include_blocked_roots_their_children_and_system_drive_root()
    {
        Assert.True(_filter.IsProtectedLocation(_blocked));
        Assert.True(_filter.IsProtectedLocation(Path.Combine(_blocked, "System32")));
        Assert.True(_filter.IsProtectedLocation(@"C:\"));
        Assert.False(_filter.IsProtectedLocation(_blocked + "Backup")); // prefix match is not containment
        Assert.False(_filter.IsProtectedLocation(_root));
    }

    [Fact]
    public void Default_filter_protects_windows_and_program_files()
    {
        var filter = SafetyFilter.CreateDefault();
        Assert.True(filter.IsProtectedLocation(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.True(filter.IsProtectedLocation(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
        Assert.False(filter.IsProtectedLocation(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
    }

    [Fact]
    public void Scan_finds_user_files_recursively_and_skips_unsafe_ones()
    {
        Touch("notes.txt");
        Touch(@"Photos\2024\beach.jpg");
        Touch("installer.exe");
        Touch("library.dll");                       // blocked extension (and root stays exempt from program-folder rule)
        Touch("shortcut.lnk");                      // blocked extension
        Touch("movie.mp4.crdownload");              // download in progress
        File.SetAttributes(Touch("secret.txt"), FileAttributes.Hidden);
        Touch(@"FakeWindows\system.txt");           // protected location
        Touch(@"Web\node_modules\pkg\index.js");    // skipped folder name
        Touch("pagefile.sys");                      // critical name
        Touch("NTUSER.DAT.LOG1");                   // registry hive log
        Touch(@"Recovery\photo.png");               // "Recovery" is only a system folder at a drive root

        Assert.Equal(["installer.exe", "notes.txt", @"Photos\2024\beach.jpg", @"Recovery\photo.png"], ScanNames());
    }

    [Fact]
    public void Program_folders_list_only_user_content_flagged_as_important()
    {
        Touch(@"Game\game.exe");                    // program part: hidden
        Touch(@"Game\engine.dll");                  // marks the folder as a program folder
        Touch(@"Game\settings.json");               // program part: hidden
        Touch(@"Game\Music\theme.mp3");             // user content in a subfolder: listed, flagged
        Touch(@"Code\App.csproj");
        Touch(@"Code\readme.md");                   // listed, flagged
        Touch(@"Loose\photo.jpg");                  // normal folder: not flagged

        var items = FileScanner.Scan([_root], _filter).ToDictionary(f => Path.GetRelativePath(_root, f.FullPath));

        Assert.Equal([@"Code\readme.md", @"Game\Music\theme.mp3", @"Loose\photo.jpg"], items.Keys.Order());
        Assert.True(items[@"Game\Music\theme.mp3"].InProgramFolder);
        Assert.True(items[@"Code\readme.md"].InProgramFolder);
        Assert.False(items[@"Loose\photo.jpg"].InProgramFolder);
    }

    [Fact]
    public void TryGetItem_applies_the_same_rules_as_scan()
    {
        var photo = Touch(@"Loose\photo.jpg");
        var song = Touch(@"Game\Music\theme.mp3");
        Touch(@"Game\engine.dll");
        var config = Touch(@"Game\settings.json");
        var hiddenPkg = Touch(@"Web\node_modules\a.png");

        Assert.False(FileScanner.TryGetItem(photo, [_root], _filter)!.InProgramFolder);
        Assert.True(FileScanner.TryGetItem(song, [_root], _filter)!.InProgramFolder);
        Assert.Null(FileScanner.TryGetItem(config, [_root], _filter));
        Assert.Null(FileScanner.TryGetItem(hiddenPkg, [_root], _filter));
        Assert.Null(FileScanner.TryGetItem(photo, [Path.Combine(_root, "Game")], _filter)); // outside the folders
    }

    [Fact]
    public void Destinations_are_skipped_and_top_level_only_folders_leave_subfolders_out()
    {
        var nested = Touch(@"Downloads\Trip\beach.jpg");
        var sorted = Touch(@"Downloads\Sorted\done.pdf");        // a destination inside the scanned folder: already organized
        Touch(@"Downloads\Trip\Sorted\x.jpg");                  // same folder name elsewhere: not a destination
        var loose = Touch(@"Desktop\loose.pdf");
        var desktopSub = Touch(@"Desktop\Project\notes.txt");   // Desktop is scanned without subfolders
        var downloads = Path.Combine(_root, "Downloads");
        var desktop = Path.Combine(_root, "Desktop");
        var scope = new ScanScope([downloads, desktop], TopLevelOnly: [desktop], Excluded: [Path.Combine(downloads, "Sorted") + "\\"]);

        var names = FileScanner.Scan(scope, _filter).Select(f => Path.GetRelativePath(_root, f.FullPath)).Order();
        Assert.Equal([@"Desktop\loose.pdf", @"Downloads\Trip\beach.jpg", @"Downloads\Trip\Sorted\x.jpg"], names);

        // live updates follow the same rules
        var items = FileScanner.TryGetItems([loose, sorted, nested, desktopSub], scope, _filter);
        Assert.NotNull(items[loose]);
        Assert.Null(items[sorted]);
        Assert.NotNull(items[nested]);
        Assert.Null(items[desktopSub]);

        // a picked folder is scanned even when it is also excluded (a destination picked as a folder to organize)
        Assert.Single(FileScanner.Scan(new ScanScope([Path.Combine(downloads, "Sorted")], Excluded: [Path.Combine(downloads, "Sorted")]), _filter));
    }

    [Fact]
    public void Top_level_only_folder_inside_a_full_one_keeps_its_subfolders()
    {
        Touch(@"Docs\Inbox\Sub\a.txt");
        var scope = new ScanScope([Path.Combine(_root, "Docs"), Path.Combine(_root, @"Docs\Inbox")], TopLevelOnly: [Path.Combine(_root, @"Docs\Inbox")]);
        Assert.Single(FileScanner.Scan(scope, _filter));
        Assert.NotNull(FileScanner.TryGetItems([Path.Combine(_root, @"Docs\Inbox\Sub\a.txt")], scope, _filter).Values.Single());
    }

    [Fact]
    public void Scan_visits_overlapping_folders_once()
    {
        Touch(@"Downloads\a.pdf");
        Assert.Equal([@"Downloads\a.pdf"], ScanNames(_root, Path.Combine(_root, "Downloads")));
    }

    [Fact]
    public void Scan_ignores_protected_and_missing_folders()
    {
        Touch(@"FakeWindows\a.txt");
        Assert.Empty(ScanNames(_blocked, Path.Combine(_root, "does-not-exist")));
    }

    [Fact]
    public void Scan_can_be_cancelled()
    {
        Touch("a.txt");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FileScanner.Scan([_root], _filter, cts.Token).ToList());
    }
}
