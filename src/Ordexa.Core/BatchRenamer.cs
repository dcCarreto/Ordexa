using System.Globalization;
using System.Text.RegularExpressions;

namespace Ordexa.Core;

public enum TextCase { Unchanged, Upper, Lower, Title }

/// <param name="Pattern">Tokens: {name}, {ext}, {n} / {n:000} (counter), {date} / {date:yyyy-MM-dd} (last modified).</param>
public sealed record RenameOptions(
    string Pattern = "{name}",
    string Find = "",
    string Replace = "",
    bool UseRegex = false,
    TextCase Case = TextCase.Unchanged,
    string Prefix = "",
    string Suffix = "",
    int StartNumber = 1);

public sealed record RenamePreview(string SourcePath, string NewName, string? Error)
{
    public string CurrentName => Path.GetFileName(SourcePath);
    public bool Changed => !string.Equals(CurrentName, NewName, StringComparison.Ordinal);
}

public static partial class BatchRenamer
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex(@"\{(name|ext|n|date)(?::([^}]*))?\}", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();

    /// <summary>Computes the new names (extension kept) and flags every row that cannot be applied.</summary>
    public static IReadOnlyList<RenamePreview> Preview(IReadOnlyList<FileItem> files, RenameOptions options)
    {
        Regex? find = null;
        if (options.UseRegex && options.Find.Length > 0)
        {
            try
            {
                find = new Regex(options.Find, RegexOptions.None, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException)
            {
                return files.Select(f => new RenamePreview(f.FullPath, f.Name, "Invalid regular expression.")).ToList();
            }
        }

        List<string> names;
        try
        {
            names = files.Select((file, index) => BuildName(file, index, options, find)).ToList();
        }
        catch (Exception ex) when (ex is FormatException or RegexMatchTimeoutException)
        {
            // "{date:%}" or "{n:D99999999999}" while the user is still typing; a pathological regex.
            var error = ex is FormatException
                ? Text.Pick("Invalid number or date format.", "Formato de número ou data inválido.")
                : Text.Pick("The search pattern takes too long.", "O padrão de busca demora demais.");
            return files.Select(f => new RenamePreview(f.FullPath, f.Name, error)).ToList();
        }

        var targets = files.Select((f, i) => Path.Combine(f.Folder, names[i])).ToList();
        var duplicates = targets.GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
                                .Where(g => g.Count() > 1).Select(g => g.Key)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sources = files.Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // A row that keeps its current name is never an error (".env" has no base name but is left alone).
        return files.Select((f, i) => new RenamePreview(f.FullPath, names[i],
            string.Equals(f.Name, names[i], StringComparison.Ordinal) ? null :
            ValidateFileName(names[i])
            ?? (duplicates.Contains(targets[i]) ? Text.Pick("Duplicate name.", "Nome repetido.") : null)
            ?? (!sources.Contains(targets[i]) && File.Exists(targets[i]) ? Text.Pick("A file with this name already exists.", "Já existe um arquivo com este nome.") : null)))
            .ToList();
    }

    /// <summary>Returns why a file name is not valid on Windows, or null if it is.</summary>
    public static string? Validate(string fileName)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(baseName))
            return Text.Pick("Name is empty.", "O nome está vazio.");
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Text.Pick("Contains invalid characters.", "Contém caracteres não permitidos.");
        if (fileName.EndsWith('.') || fileName.EndsWith(' '))
            return Text.Pick("Cannot end with a dot or space.", "Não pode terminar com ponto ou espaço.");
        if (ReservedNames.Contains(baseName.Split('.')[0].Trim()))
            return Text.Pick("Reserved name.", "Nome reservado pelo Windows.");
        if (fileName.Length > 255)
            return Text.Pick("Name is too long.", "O nome é longo demais.");
        return null;
    }

    /// <summary><see cref="Validate"/> plus the names Ordexa never gives a file (".dll", ".lnk", "desktop.ini"…): they would vanish from the list.</summary>
    public static string? ValidateFileName(string fileName) =>
        Validate(fileName) ?? (CriticalPaths.IsCriticalName(fileName) ? Text.Pick("Windows or program file name; choose another.", "Nome de arquivo do Windows ou de programa; escolha outro.") : null);

    private static string BuildName(FileItem file, int index, RenameOptions o, Regex? find)
    {
        var originalBase = Path.GetFileNameWithoutExtension(file.Name);
        var ext = Path.GetExtension(file.Name);

        var name = TokenRegex().Replace(o.Pattern, m =>
        {
            var format = m.Groups[2].Success ? m.Groups[2].Value : null;
            return m.Groups[1].Value.ToLowerInvariant() switch
            {
                "name" => originalBase,
                "ext" => ext.TrimStart('.'),
                "n" => (o.StartNumber + index).ToString(format, CultureInfo.InvariantCulture),
                _ => file.LastModified.ToString(format ?? "yyyy-MM-dd", CultureInfo.InvariantCulture),
            };
        });

        if (o.Find.Length > 0)
            name = find is not null ? find.Replace(name, o.Replace) : name.Replace(o.Find, o.Replace, StringComparison.OrdinalIgnoreCase);

        name = o.Case switch
        {
            TextCase.Upper => name.ToUpperInvariant(),
            TextCase.Lower => name.ToLowerInvariant(),
            TextCase.Title => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name.ToLower(CultureInfo.CurrentCulture)),
            _ => name,
        };

        return o.Prefix + name + o.Suffix + ext;
    }
}
