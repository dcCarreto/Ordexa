namespace Ordexa.Core;

/// <summary>
/// "Files of this kind (from this folder) go to that destination". Applied only when the user asks, never by itself.
/// Empty <see cref="Category"/>/<see cref="Extensions"/>/<see cref="FromFolder"/> mean "any".
/// </summary>
/// <param name="Extensions">Typed by the user: "pdf", ".pdf, .docx" or "*.pdf; *.txt".</param>
public sealed record SortingRule(FileCategory? Category, string? Extensions, string? FromFolder, string Destination)
{
    /// <summary>False for rules from a hand-edited settings file that cannot be used (no destination, relative path…).</summary>
    public bool IsUsable() =>
        Destination is not null && Path.IsPathFullyQualified(Destination)
        && (Category is null || Enum.IsDefined(Category.Value))
        && (string.IsNullOrEmpty(FromFolder) || Path.IsPathFullyQualified(FromFolder));

    public bool Matches(FileItem file) =>
        (Category is not { } category || file.Category == category)
        && (ExtensionList(Extensions) is not { Count: > 0 } extensions || extensions.Contains(Path.GetExtension(file.Name)))
        && (string.IsNullOrEmpty(FromFolder) || IsInside(file.FullPath, FromFolder))
        && !IsInside(file.FullPath, Destination); // already where the rule would put it

    public static HashSet<string> ExtensionList(string? text) =>
        (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => "." + e.TrimStart('*', '.'))
            .Where(e => e.Length > 1)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where each file goes: the first matching rule wins, files no rule matches stay put.</summary>
    public static List<(string Folder, List<FileItem> Files)> Plan(IEnumerable<SortingRule> rules, IEnumerable<FileItem> files)
    {
        var usable = rules.Where(r => r.IsUsable()).ToList();
        return files
            .Select(f => (File: f, Rule: usable.FirstOrDefault(r => r.Matches(f))))
            .Where(x => x.Rule is not null)
            .GroupBy(x => x.Rule!.Destination, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Select(x => x.File).ToList()))
            .ToList();
    }

    private static bool IsInside(string path, string folder) =>
        path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
