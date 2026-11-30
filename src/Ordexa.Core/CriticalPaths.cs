namespace Ordexa.Core;

/// <summary>
/// The blacklist of everything Windows and installed programs need to work.
/// Ordexa never lists these (<see cref="SafetyFilter"/>), and <see cref="FileOperations"/> refuses to move, copy over,
/// rename, delete or restore onto them, whatever path reaches it (a bug, drag and drop, a hand-edited history.json).
/// <para>
/// Folders are protected as a whole: that covers every Windows file (tens of thousands, different in each version)
/// without naming them one by one. Names and extensions cover the critical files that live outside those folders.
/// </para>
/// </summary>
public static class CriticalPaths
{
    /// <summary>Protected with everything inside, on this PC.</summary>
    public static IReadOnlyList<string> ProtectedRoots { get; } = BuildProtectedRoots();

    /// <summary>System folders protected when they sit directly at the root of any drive (C:\, D:\, a USB stick…).</summary>
    public static readonly HashSet<string> DriveRootFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows itself, an older installation, upgrade and reset leftovers
        "Windows", "Windows.old", "$Windows.~BT", "$Windows.~WS", "$WINDOWS.~Q", "$GetCurrent", "$SysReset", "$WinREAgent",
        // installed programs, Store apps and games installed on another drive
        "Program Files", "Program Files (x86)", "ProgramData", "WindowsApps", "WpSystem", "MSOCache",
        // boot, recovery and file system internals
        "Boot", "EFI", "Recovery", "System Volume Information", "$Recycle.Bin", "Config.Msi", "PerfLogs",
        // compatibility junction and OneDrive's work folder
        "Documents and Settings", "OneDriveTemp",
    };

    /// <summary>Folder names that are system internals wherever they appear.</summary>
    public static readonly HashSet<string> FolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Config.Msi", "$WinREAgent",
    };

    /// <summary>Critical files by exact name, in any folder.</summary>
    public static readonly HashSet<string> FileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // memory and crash files at the drive root
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log", "DumpStack.log.tmp",
        // boot loaders (current and legacy)
        "bootmgr", "BOOTNXT", "BOOTSECT.BAK", "bootTel.dat", "ntldr", "NTDETECT.COM", "boot.ini", "io.sys", "msdos.sys",
        "config.sys", "autoexec.bat",
        // drive and folder settings Windows reads
        "autorun.inf", "desktop.ini", "thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", "IconCache.db",
    };

    /// <summary>User registry hives and their logs: "ntuser.dat", "ntuser.dat.LOG1", "UsrClass.dat{guid}.TM.blf"…</summary>
    public static readonly string[] FileNamePrefixes = ["ntuser.", "UsrClass.dat"];

    /// <summary>Critical files by extension, in any folder.</summary>
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // code that Windows and programs load
        ".dll", ".sys", ".drv", ".ocx", ".cpl", ".efi", ".mui", ".mun", ".ax", ".acm", ".tlb", ".olb", ".ime", ".tsp", ".rll", ".vxd", ".386",
        // system and program configuration and data
        ".ini", ".dat", ".cat", ".manifest", ".nls", ".msstyles", ".pnf", ".mof",
        // registry transaction logs, event and trace logs, prefetch, search index databases
        ".regtrans-ms", ".blf", ".evtx", ".etl", ".pf", ".edb", ".jrs", ".jfm",
        // shortcuts (their targets are elsewhere), temporary files, downloads still in progress
        ".lnk", ".url", ".tmp", ".crdownload", ".part", ".partial",
    };

    private static readonly Lazy<SafetyFilter> Default = new(SafetyFilter.CreateDefault);

    /// <summary>True when the file name alone marks a critical file (name, registry hive or extension).</summary>
    public static bool IsCriticalName(string fileName) =>
        FileNames.Contains(fileName)
        || FileNamePrefixes.Any(p => fileName.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        || Extensions.Contains(Path.GetExtension(fileName));

    /// <summary>True when nothing may be created in or taken from this folder.</summary>
    public static bool IsCriticalFolder(string folder)
    {
        try
        {
            return Default.Value.IsProtectedLocation(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return true; // a path Windows cannot even parse is refused, not guessed
        }
    }

    /// <summary>
    /// The last line of defense, checked by every file operation: protected folder (including files right at C:\),
    /// critical name or extension, or a file Windows marked as System.
    /// </summary>
    public static bool IsCritical(string filePath)
    {
        try
        {
            var full = Path.GetFullPath(filePath);
            var folder = Path.GetDirectoryName(full);
            return folder is null // a drive root itself
                || IsCriticalName(Path.GetFileName(full))
                || Default.Value.IsProtectedLocation(folder)
                || (File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.System));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static string[] BuildProtectedRoots()
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = Folder(Environment.SpecialFolder.UserProfile);
        var users = Path.GetDirectoryName(profile) ?? "";
        string[] roots =
        [
            Folder(Environment.SpecialFolder.Windows),             // C:\Windows (System32, drivers, WinSxS, fonts…)
            Environment.GetEnvironmentVariable("windir") ?? "",
            Folder(Environment.SpecialFolder.ProgramFiles),        // C:\Program Files
            Folder(Environment.SpecialFolder.ProgramFilesX86),     // C:\Program Files (x86)
            Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
            Folder(Environment.SpecialFolder.CommonApplicationData), // C:\ProgramData
            Path.Combine(profile, "AppData"),                      // Local, LocalLow, Roaming (settings of every program)
            Folder(Environment.SpecialFolder.ApplicationData),     // in case AppData is redirected
            Folder(Environment.SpecialFolder.LocalApplicationData),
            users.Length > 0 ? Path.Combine(users, "Default") : "", // template for new Windows accounts
            users.Length > 0 ? Path.Combine(users, "Default User") : "",
            users.Length > 0 ? Path.Combine(users, "All Users") : "",
        ];
        return roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
