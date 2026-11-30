using System.Security.Cryptography;

namespace Ordexa.Core;

/// <summary>Finds files with identical content: same size first, then the same SHA-256.</summary>
public static class Duplicates
{
    /// <summary>
    /// Groups of two or more identical files, largest files first. Empty files and files that cannot be read are left out.
    /// <paramref name="cache"/> keeps hashes between calls (a changed file is a different <see cref="FileItem"/>, so it is hashed again).
    /// </summary>
    public static List<List<FileItem>> Find(IEnumerable<FileItem> files, IDictionary<FileItem, string>? cache = null, CancellationToken ct = default)
    {
        cache ??= new Dictionary<FileItem, string>();
        var groups = new List<List<FileItem>>();
        // shortcut: files of the same size are hashed whole; hashing the first few KB first would be faster for many same-size videos.
        foreach (var sameSize in files.Where(f => f.Size > 0).GroupBy(f => f.Size).Where(g => g.Count() > 1).OrderByDescending(g => g.Key))
        {
            var byHash = new Dictionary<string, List<FileItem>>();
            foreach (var file in sameSize.DistinctBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (!cache.TryGetValue(file, out var hash))
                {
                    if (Hash(file.FullPath) is not { } computed)
                        continue;
                    cache[file] = hash = computed;
                }
                if (!byHash.TryGetValue(hash, out var group))
                    byHash[hash] = group = [];
                group.Add(file);
            }
            groups.AddRange(byHash.Values.Where(g => g.Count > 1));
        }
        return groups;
    }

    /// <summary>The copy to keep: the oldest, then the shortest path ("photo.jpg" over "photo (1).jpg").</summary>
    public static FileItem Keeper(IEnumerable<FileItem> group) =>
        group.OrderBy(f => f.LastModified).ThenBy(f => f.FullPath.Length).ThenBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase).First();

    private static string? Hash(string path)
    {
        // Reading a file that is only in the cloud (OneDrive) would download it: leave those out.
        if (FileItem.IsOnlineOnly(path))
            return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // locked, gone or online-only and unreachable: not counted as a duplicate
        }
    }
}
