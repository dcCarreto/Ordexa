using System.IO;
using System.Runtime.InteropServices;

namespace Ordexa.App;

public sealed record SuggestedFolder(string Label, string Path, string Glyph);

internal static class AppPaths
{
    private static readonly string DataFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ordexa");

    public static string Settings => Path.Combine(DataFolder, "settings.json");
    public static string History => Path.Combine(DataFolder, "history.json");
    public static string Log => Path.Combine(DataFolder, "log.txt");
    /// <summary>Browser data of the SVG preview (WebView2 needs a folder it can write to).</summary>
    public static string WebView => Path.Combine(DataFolder, "WebView2");
    /// <summary>Downloaded installer of a new version, until it is installed.</summary>
    public static string Updates => Path.Combine(DataFolder, "Updates");

    /// <summary>Common user folders offered on first run (resolved through Windows, so moved/OneDrive folders work).</summary>
    public static IReadOnlyList<SuggestedFolder> SuggestedFolders() =>
    [
        new(L.Get("Folder_Downloads"), Downloads(), ""),
        new(L.Get("Folder_Desktop"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ""),
        new(L.Get("Folder_Documents"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ""),
        new(L.Get("Folder_Pictures"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), ""),
        new(L.Get("Folder_Music"), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), ""),
        new(L.Get("Folder_Videos"), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), ""),
    ];

    // .NET has no SpecialFolder for Downloads.
    private static string Downloads()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var ptr) != 0)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try
        {
            return Marshal.PtrToStringUni(ptr)!;
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
