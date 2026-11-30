namespace Ordexa.Core;

/// <summary>
/// Decides what Ordexa must never list or touch: system locations, program folders,
/// hidden/system items and files other software depends on.
/// </summary>
public sealed class SafetyFilter
{
    // Tool and dependency folders inside projects (not Windows-critical, but never user files); system folder names come from CriticalPaths.
    private static readonly HashSet<string> SkippedFolderNames = new(CriticalPaths.FolderNames, StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", ".vs", ".idea", ".venv", "node_modules", "__pycache__",
    };

    // A folder containing any of these is a program or code project: only user content is listed there, flagged.
    private static readonly HashSet<string> ProgramMarkerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package.json", "pom.xml", "build.gradle", "Cargo.toml", "go.mod", "pyproject.toml", "CMakeLists.txt", "Makefile",
    };

    private static readonly HashSet<string> ProgramMarkerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".sln", ".slnx", ".csproj", ".vbproj", ".fsproj", ".vcxproj",
    };

    private readonly string[] _blockedRoots;
    private readonly string _systemDriveRoot;

    public SafetyFilter(IEnumerable<string> blockedRoots, string systemDriveRoot)
    {
        _blockedRoots = blockedRoots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(Normalize).Distinct().ToArray();
        _systemDriveRoot = Normalize(systemDriveRoot);
    }

    public static SafetyFilter CreateDefault()
    {
        var systemDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
        return new SafetyFilter(CriticalPaths.ProtectedRoots, systemDrive);
    }

    /// <summary>True when a folder may not be scanned or used as a destination.</summary>
    public bool IsProtectedLocation(string path)
    {
        var full = Normalize(path);
        return string.Equals(full, _systemDriveRoot, StringComparison.OrdinalIgnoreCase)
            || _blockedRoots.Any(root => IsSameOrUnder(full, root))
            || UnderSystemFolderAtDriveRoot(full);
    }

    // "D:\Program Files\…", "E:\WindowsApps\…", "F:\$Recycle.Bin\…": system folders on any drive.
    private static bool UnderSystemFolderAtDriveRoot(string full)
    {
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || full.Length <= root.Length)
            return false;
        var first = full[root.Length..].Split(Path.DirectorySeparatorChar, 2)[0];
        return CriticalPaths.DriveRootFolders.Contains(first);
    }

    public bool IsSkippedDirectory(DirectoryInfo dir) =>
        HasAttribute(dir, FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)
        || SkippedFolderNames.Contains(dir.Name)
        || IsProtectedLocation(dir.FullName);

    /// <summary>True when a folder's direct entries show it belongs to a program or code project.</summary>
    public static bool IsProgramFolder(IEnumerable<FileSystemInfo> entries) =>
        entries.Any(e => ProgramMarkerNames.Contains(e.Name)
                         || (e is FileInfo && ProgramMarkerExtensions.Contains(e.Extension)));

    /// <summary>Categories a person creates or collects; everything else in a program folder is a program part.</summary>
    public static bool IsUserContent(FileCategory category) => category is
        FileCategory.Documents or FileCategory.Spreadsheets or FileCategory.Presentations or
        FileCategory.Pdf or FileCategory.Images or FileCategory.Audio or FileCategory.Video;

    // Reparse-point files are allowed on purpose: OneDrive cloud placeholders are reparse points.
    public static bool IsSkippedFile(FileInfo file) =>
        HasAttribute(file, FileAttributes.Hidden | FileAttributes.System)
        || CriticalPaths.IsCriticalName(file.Name);

    private static bool HasAttribute(FileSystemInfo info, FileAttributes any) => (info.Attributes & any) != 0;

    internal static bool IsSameOrUnder(string path, string root) =>
        path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
        && (path.Length == root.Length || path[root.Length] == Path.DirectorySeparatorChar || root.EndsWith(Path.DirectorySeparatorChar));

    // Full path without trailing separator, except for drive roots ("C:\").
    internal static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.EndsWith(':') ? trimmed + Path.DirectorySeparatorChar : trimmed;
    }
}
