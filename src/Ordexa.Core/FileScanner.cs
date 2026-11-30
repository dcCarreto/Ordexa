namespace Ordexa.Core;

/// <summary>What to scan: the folders the user picked and the folders whose files are already organized.</summary>
/// <param name="Folders">Folders to scan.</param>
/// <param name="TopLevelOnly">Picked folders scanned without their subfolders (unless another picked folder already includes them).</param>
/// <param name="Excluded">Folders skipped with everything inside, such as the destinations: files there are already organized.</param>
public sealed record ScanScope(IReadOnlyCollection<string> Folders, IReadOnlyCollection<string>? TopLevelOnly = null, IReadOnlyCollection<string>? Excluded = null);

public static class FileScanner
{
    /// <summary>
    /// Lazily yields every listable file under the given folders (recursive).
    /// Overlapping folders are visited once; unreadable folders are skipped.
    /// </summary>
    public static IEnumerable<FileItem> Scan(IEnumerable<string> folders, SafetyFilter filter, CancellationToken ct = default) =>
        Scan(new ScanScope(folders.ToList()), filter, ct);

    public static IEnumerable<FileItem> Scan(ScanScope scope, SafetyFilter filter, CancellationToken ct = default)
    {
        var rules = new Rules(scope, filter);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<(DirectoryInfo Dir, bool InProgram)>(rules.Roots.Select(r => (new DirectoryInfo(r), false)));

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, inProgram) = pending.Pop();
            var path = SafetyFilter.Normalize(dir.FullName);
            if (!visited.Add(path))
                continue;

            var entries = TryList(dir);
            if (entries is null)
                continue;

            // Folders the user picked are never treated as program folders: one stray .dll in Downloads must not affect all of Downloads.
            var isRoot = rules.Roots.Contains(path);
            inProgram |= !isRoot && SafetyFilter.IsProgramFolder(entries);
            var descend = !isRoot || !rules.Shallow.Contains(path);

            foreach (var entry in entries)
            {
                switch (entry)
                {
                    case DirectoryInfo sub when descend && rules.MayEnter(sub):
                        pending.Push((sub, inProgram));
                        break;
                    case FileInfo file when IsListable(file, inProgram):
                        yield return FileItem.From(file, inProgram);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Applies the same rules as <see cref="Scan"/> to a single file (used for live updates).
    /// Returns null when the file is missing, outside the folders or not listable.
    /// </summary>
    public static FileItem? TryGetItem(string filePath, IEnumerable<string> folders, SafetyFilter filter) =>
        TryGetItems([filePath], new ScanScope(folders.ToList()), filter)[filePath];

    /// <summary>
    /// <see cref="TryGetItem"/> for many paths at once (after an operation, or a burst of live changes):
    /// the program-folder check of each folder is done once, not once per file.
    /// </summary>
    public static Dictionary<string, FileItem?> TryGetItems(IEnumerable<string> paths, ScanScope scope, SafetyFilter filter)
    {
        var rules = new Rules(scope, filter);
        var programFolders = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, FileItem?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
            result[path] = TryGetOne(path, rules, programFolders);
        return result;
    }

    private static FileItem? TryGetOne(string filePath, Rules rules, Dictionary<string, bool> programFolders)
    {
        FileInfo file;
        try
        {
            file = new FileInfo(filePath);
            if (!file.Exists || file.Directory is null)
                return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var full = SafetyFilter.Normalize(file.FullName);
        var root = rules.Roots.Where(r => SafetyFilter.IsSameOrUnder(full, r)).MaxBy(r => r.Length);
        if (root is null)
            return null;
        if (rules.Shallow.Contains(root) && !string.Equals(SafetyFilter.Normalize(file.Directory.FullName), root, StringComparison.OrdinalIgnoreCase))
            return null; // in a subfolder of a folder scanned without its subfolders

        var inProgram = false;
        for (var dir = file.Directory; dir is not null; dir = dir.Parent)
        {
            var path = SafetyFilter.Normalize(dir.FullName);
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase))
                break;
            if (!rules.MayEnter(dir))
                return null;
            if (!programFolders.TryGetValue(path, out var isProgram))
                programFolders[path] = isProgram = TryList(dir) is { } entries && SafetyFilter.IsProgramFolder(entries);
            inProgram |= isProgram;
        }

        return IsListable(file, inProgram) ? FileItem.From(file, inProgram) : null;
    }

    // The scope resolved once per scan: usable roots, which of them stay shallow, and the excluded folders.
    private sealed class Rules
    {
        public readonly HashSet<string> Roots;
        public readonly HashSet<string> Shallow;
        private readonly HashSet<string> _excluded;
        private readonly SafetyFilter _filter;

        public Rules(ScanScope scope, SafetyFilter filter)
        {
            _filter = filter;
            Roots = scope.Folders.Where(f => Directory.Exists(f) && !filter.IsProtectedLocation(f)).Select(SafetyFilter.Normalize)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var deep = Roots.Except(Normalized(scope.TopLevelOnly), StringComparer.OrdinalIgnoreCase).ToList();
            // A top-level-only folder inside a folder that includes subfolders is included by that one anyway.
            Shallow = Roots.Except(deep, StringComparer.OrdinalIgnoreCase)
                .Where(s => !deep.Any(d => SafetyFilter.IsSameOrUnder(s, d)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _excluded = Normalized(scope.Excluded).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        // Never a root: a picked folder is scanned even when it is also a destination.
        public bool MayEnter(DirectoryInfo dir) =>
            !_filter.IsSkippedDirectory(dir) && !_excluded.Contains(SafetyFilter.Normalize(dir.FullName));

        private static IEnumerable<string> Normalized(IEnumerable<string>? paths) =>
            (paths ?? []).Where(p => Path.IsPathFullyQualified(p)).Select(SafetyFilter.Normalize);
    }

    private static bool IsListable(FileInfo file, bool inProgram) =>
        !SafetyFilter.IsSkippedFile(file)
        && (!inProgram || SafetyFilter.IsUserContent(FileCategorizer.FromExtension(file.Extension)));

    private static FileSystemInfo[]? TryList(DirectoryInfo dir)
    {
        try
        {
            return dir.GetFileSystemInfos();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
