using System.Text.Json;

namespace Ordexa.Core;

public sealed class AppSettings
{
    public List<string> ScanFolders { get; set; } = [];
    public List<string> Destinations { get; set; } = [];
    /// <summary>Scan folders whose subfolders are left out.</summary>
    public List<string> TopLevelOnly { get; set; } = [];
    public WindowPlacement? Window { get; set; }
    /// <summary>File list sort: the column's sort member ("Name", "Size"…) and direction.</summary>
    public string? SortBy { get; set; }
    public bool SortDescending { get; set; }
    /// <summary>Applied with "Apply rules"; entries may be null or unusable in a hand-edited file (see <see cref="SortingRule.IsUsable"/>).</summary>
    public List<SortingRule?> Rules { get; set; } = [];
    /// <summary>Closing the window keeps Ordexa in the notification area (null = yes).</summary>
    public bool? CloseToTray { get; set; }
    /// <summary>"en" or "pt-BR"; null follows the Windows display language.</summary>
    public string? Language { get; set; }
    /// <summary>Looks for new versions on GitHub once a day (null = yes).</summary>
    public bool? CheckForUpdates { get; set; }
}

public sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool Maximized);

public static class JsonStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// Loads a JSON file; a missing or unreadable file gives defaults, a corrupt one is kept aside as .bak.
    /// Values inside may still be null (the file can be edited by hand): callers check them.
    /// </summary>
    public static T Load<T>(string path) where T : new()
    {
        string json;
        try
        {
            if (!File.Exists(path))
                return new T();
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new T(); // locked by another program or no permission: start with defaults rather than not at all
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Options) ?? new T();
        }
        catch (JsonException)
        {
            try
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            return new T();
        }
    }

    /// <summary>Writes through a temporary file so a crash never leaves a half-written file.</summary>
    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }
}
