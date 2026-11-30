namespace Ordexa.Core;

/// <summary>A user file shown in the list.</summary>
/// <param name="InProgramFolder">True when the file sits inside a folder that looks like a program or game
/// (it still shows, but Ordexa asks before changing it).</param>
public sealed record FileItem(string FullPath, string Name, long Size, DateTime LastModified, FileCategory Category, bool InProgramFolder = false)
{
    public string Folder => Path.GetDirectoryName(FullPath) ?? "";

    // What a screen reader says for the row (and how UI tests find it); the record default lists every property.
    public override string ToString() => FullPath;

    public static FileItem From(FileInfo file, bool inProgramFolder = false) =>
        new(file.FullName, file.Name, file.Length, file.LastWriteTime, FileCategorizer.FromExtension(file.Extension), inProgramFolder);

    /// <summary>True for a file kept only in the cloud (OneDrive and similar): reading it downloads it.</summary>
    public static bool IsOnlineOnly(string path)
    {
        const FileAttributes RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;
        try
        {
            return (File.GetAttributes(path) & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
