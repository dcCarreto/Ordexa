namespace Ordexa.Core;

public enum FileCategory
{
    Other,
    Documents,
    Spreadsheets,
    Presentations,
    Pdf,
    Images,
    Audio,
    Video,
    Installers,
    Archives,
}

public static class FileCategorizer
{
    private static readonly Dictionary<string, FileCategory> ByExtension = Build(
        (FileCategory.Documents, [".doc", ".docx", ".odt", ".rtf", ".txt", ".md", ".epub"]),
        (FileCategory.Spreadsheets, [".xls", ".xlsx", ".xlsm", ".xlsb", ".ods", ".csv", ".tsv"]),
        (FileCategory.Presentations, [".ppt", ".pptx", ".ppsx", ".pps", ".odp"]),
        (FileCategory.Pdf, [".pdf"]),
        (FileCategory.Images, [".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".avif", ".svg", ".tif", ".tiff",
            ".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf", ".rw2"]), // camera RAW
        (FileCategory.Audio, [".mp3", ".wav", ".flac", ".m4a", ".ogg", ".opus", ".aac", ".wma", ".aif", ".aiff"]),
        (FileCategory.Video, [".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".mpg", ".mpeg", ".3gp", ".mts", ".m2ts"]),
        (FileCategory.Installers, [".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle"]),
        (FileCategory.Archives, [".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".iso"]));

    public static FileCategory FromExtension(string extension) =>
        ByExtension.GetValueOrDefault(extension, FileCategory.Other);

    private static Dictionary<string, FileCategory> Build(params (FileCategory Category, string[] Extensions)[] groups) =>
        groups.SelectMany(g => g.Extensions.Select(ext => (ext, g.Category)))
              .ToDictionary(x => x.ext, x => x.Category, StringComparer.OrdinalIgnoreCase);
}
