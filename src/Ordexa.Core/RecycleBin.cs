using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Ordexa.Core;

/// <summary>
/// Sends files to the Windows Recycle Bin and restores them, so deletes can be undone.
/// </summary>
public static class RecycleBin
{
    /// <summary>
    /// Moves a file to the Recycle Bin. Returns the path of the copy stored inside the bin (needed to restore it),
    /// or null if Windows deleted it permanently after the user accepted the "too big for the Recycle Bin" warning.
    /// </summary>
    /// <exception cref="IOException">The file could not be deleted, or the user chose to keep it.</exception>
    public static string? Recycle(string path)
    {
        var bin = BinFolder(path);
        var before = bin is null ? null : InfoFiles(bin).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var op = new ShFileOpStruct
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0\0",
            // No confirmation (Ordexa asks first), but Windows still warns before deleting permanently a file that cannot be recycled.
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOF_SILENT | FOF_NOERRORUI,
        };
        var code = SHFileOperation(ref op);
        const int ErrorCancelled = 0x4C7; // the user answered No to "too big to recycle, delete permanently?"
        if (code != 0 && code != ErrorCancelled)
        {
            // Mostly Win32 codes (0x20 = open in another program), except the legacy DE_* values.
            var reason = code is (>= 0x71 and <= 0x88) or 0xB7 or 0x402 or >= 0x10000
                ? $"error 0x{code:X}"
                : new System.ComponentModel.Win32Exception(code).Message;
            throw new IOException(Text.Pick($"Could not move \"{Path.GetFileName(path)}\" to the Recycle Bin: {reason}",
                $"Não foi possível mover \"{Path.GetFileName(path)}\" para a Lixeira: {reason}"));
        }
        if (code == ErrorCancelled || op.fAnyOperationsAborted || File.Exists(path))
            throw new IOException(Text.Pick($"\"{Path.GetFileName(path)}\" was kept: it cannot go to the Recycle Bin.",
                $"\"{Path.GetFileName(path)}\" foi mantido: ele não pode ir para a Lixeira."));
        // Only the entries this delete added are read (normally one), not every file already in the bin.
        return FindStoredCopy(path, before);
    }

    /// <summary>Moves a stored copy (from <see cref="Recycle"/>) back to its original path.</summary>
    public static void Restore(string storedCopy, string originalPath)
    {
        if (!File.Exists(storedCopy))
            throw new IOException(Text.Pick($"\"{Path.GetFileName(originalPath)}\" is no longer in the Recycle Bin.",
                $"\"{Path.GetFileName(originalPath)}\" não está mais na Lixeira."));
        if (File.Exists(originalPath))
            throw new IOException(Text.Pick($"A file already exists at \"{originalPath}\".", $"Já existe um arquivo em \"{originalPath}\"."));

        Directory.CreateDirectory(Path.GetDirectoryName(originalPath)!);
        File.Move(storedCopy, originalPath);
        var info = InfoFileFor(storedCopy);
        if (File.Exists(info))
            File.Delete(info);
    }

    // Each deleted file has a "$R<id>.ext" (content) and a "$I<id>.ext" (original path + deletion time).
    // <paramref name="skip"/>: $I files known to be older (listed before the delete), not opened again.
    internal static string? FindStoredCopy(string originalPath, ISet<string>? skip = null)
    {
        var binFolder = BinFolder(originalPath);
        if (binFolder is null)
            return null;

        string? best = null;
        var bestTime = long.MinValue;
        foreach (var info in InfoFiles(binFolder))
        {
            if (skip?.Contains(info) == true || !TryReadInfo(info, out var original, out var deletedAt) || deletedAt <= bestTime
                || !string.Equals(original, originalPath, StringComparison.OrdinalIgnoreCase))
                continue;
            var content = Path.Combine(binFolder, "$R" + Path.GetFileName(info)[2..]);
            if (File.Exists(content))
                (best, bestTime) = (content, deletedAt);
        }
        return best;
    }

    // This user's part of the Recycle Bin on the file's drive, or null when there is none (yet).
    private static string? BinFolder(string path)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        if (sid is null || string.IsNullOrEmpty(root))
            return null;
        var folder = Path.Combine(root, "$Recycle.Bin", sid);
        return Directory.Exists(folder) ? folder : null;
    }

    private static IEnumerable<string> InfoFiles(string binFolder)
    {
        try
        {
            return Directory.EnumerateFiles(binFolder, "$I*", new EnumerationOptions { AttributesToSkip = 0 }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string InfoFileFor(string storedCopy) =>
        Path.Combine(Path.GetDirectoryName(storedCopy)!, "$I" + Path.GetFileName(storedCopy)[2..]);

    // $I layout: int64 version, int64 size, int64 deletion FILETIME, then the path:
    // v1 (Vista-8): fixed 260 UTF-16 chars; v2 (10+): int32 length (incl. null) + UTF-16 chars.
    private static bool TryReadInfo(string infoFile, out string originalPath, out long deletedAt)
    {
        originalPath = "";
        deletedAt = 0;
        try
        {
            using var reader = new BinaryReader(File.OpenRead(infoFile), System.Text.Encoding.Unicode);
            var version = reader.ReadInt64();
            reader.ReadInt64();
            deletedAt = reader.ReadInt64();
            var length = version switch { 1 => 260, 2 => reader.ReadInt32(), _ => -1 };
            if (length is <= 0 or > 32767)
                return false;
            originalPath = new string(reader.ReadChars(length)).TrimEnd('\0');
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOF_WANTNUKEWARNING = 0x4000;

    // shortcut: layout valid for 64-bit processes only (32-bit needs Pack = 1); the app ships as x64.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct op);
}
