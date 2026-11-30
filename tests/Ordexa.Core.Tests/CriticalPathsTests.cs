namespace Ordexa.Core.Tests;

public sealed class CriticalPathsTests
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string Documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string SystemDrive = Path.GetPathRoot(Windows)!;

    public static TheoryData<string> Critical => new()
    {
        Path.Combine(Windows, @"System32\kernel32.dll"),
        Path.Combine(Windows, "explorer.exe"),                                     // any file in Windows, whatever its type
        Path.Combine(Windows, @"System32\drivers\etc\hosts"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Some App\readme.txt"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Vendor\license.txt"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Temp\photo.jpg"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"App\notes.txt"),
        Path.Combine(SystemDrive, "pagefile.sys"),
        Path.Combine(SystemDrive, "bootmgr"),
        Path.Combine(SystemDrive, "notes.txt"),                                    // anything right at C:\
        @"D:\Program Files\Game\manual.pdf",                                       // system folders on other drives
        @"E:\WindowsApps\Package\icon.png",
        @"F:\$Recycle.Bin\S-1-5-21\$RABC.txt",
        @"G:\System Volume Information\tracking.log",
        Path.Combine(Documents, "library.dll"),                                    // critical extensions anywhere
        Path.Combine(Documents, "Shortcut.lnk"),
        Path.Combine(Documents, "desktop.ini"),                                    // critical names anywhere
        Path.Combine(Documents, "NTUSER.DAT"),
        Path.Combine(Documents, "ntuser.dat.LOG1"),
    };

    [Fact]
    public void Unparsable_paths_are_refused_not_guessed() => Assert.True(CriticalPaths.IsCritical("C:\\bad\0name.txt"));

    public static TheoryData<string> Allowed => new()
    {
        Path.Combine(Documents, "report.docx"),
        Path.Combine(Documents, @"Windows\screenshot.png"),                        // "Windows" not at a drive root
        Path.Combine(Documents, @"Recovery\photo.jpg"),
        @"D:\Photos\Program Files.jpg",
        @"D:\notes.txt",                                                           // root of a data drive
        @"D:\Backup\Windows\old.txt",
    };

    [Theory, MemberData(nameof(Critical))]
    public void Critical_paths_are_recognized(string path) => Assert.True(CriticalPaths.IsCritical(path), path);

    [Theory, MemberData(nameof(Allowed))]
    public void User_paths_are_not_critical(string path) => Assert.False(CriticalPaths.IsCritical(path), path);

    [Fact]
    public void System_folders_cannot_be_scanned_or_used_as_destinations()
    {
        var filter = SafetyFilter.CreateDefault();
        Assert.True(filter.IsProtectedLocation(@"D:\Program Files"));
        Assert.True(filter.IsProtectedLocation(@"E:\WindowsApps\Store"));
        Assert.True(filter.IsProtectedLocation(Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))!, "Default")));
        Assert.False(filter.IsProtectedLocation(@"D:\Downloads"));
    }

    [Fact]
    public void Operations_refuse_critical_files_whatever_path_reaches_them()
    {
        // A real file in a protected location (AppData), plus a forged history entry pointing into it.
        var guarded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrdexaGuardTest", Guid.NewGuid().ToString("N"));
        var user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OrdexaGuardTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(guarded);
        Directory.CreateDirectory(user);
        try
        {
            var system = Path.Combine(guarded, "settings.txt");
            var mine = Path.Combine(user, "mine.txt");
            File.WriteAllText(system, "program data");
            File.WriteAllText(mine, "mine");

            Assert.Single(FileOperations.Recycle([system]).Errors);
            Assert.Single(FileOperations.DeletePermanently([system]).Errors);
            Assert.Single(FileOperations.Rename([(system, "renamed.txt")]).Errors);
            Assert.Single(FileOperations.Transfer([system], user, copy: false, _ => ConflictChoice.Replace).Errors);
            Assert.Single(FileOperations.Transfer([mine], guarded, copy: true, _ => ConflictChoice.Replace).Errors); // nothing goes in either
            Assert.Single(FileOperations.Rename([(mine, "evil.dll")]).Errors);                                      // nor gets a system extension

            // A hand-edited history: "undo" a move that would pull the program file out, and a copy that would recycle it.
            var forged = new OperationBatch("forged", DateTime.Now,
            [
                new FileOperation(OperationKind.Move, Path.Combine(user, "stolen.txt"), system),
                new FileOperation(OperationKind.Copy, mine, system),
            ]);
            Assert.Equal(2, FileOperations.Undo(forged).Errors.Count);

            Assert.Equal("program data", File.ReadAllText(system));
            Assert.Equal("mine", File.ReadAllText(mine));
            Assert.Single(Directory.GetFiles(guarded));
            Assert.Single(Directory.GetFiles(user));
        }
        finally
        {
            Directory.Delete(guarded, recursive: true);
            Directory.Delete(user, recursive: true);
            foreach (var parent in new[] { Path.GetDirectoryName(guarded)!, Path.GetDirectoryName(user)! })
                if (!Directory.EnumerateFileSystemEntries(parent).Any())
                    Directory.Delete(parent);
        }
    }
}
