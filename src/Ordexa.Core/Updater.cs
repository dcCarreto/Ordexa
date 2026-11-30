using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ordexa.Core;

/// <summary>A newer Ordexa published as a GitHub release: its installer and the SHA-256 GitHub lists for that file.</summary>
public sealed record Update(Version Version, Uri Installer, string Sha256);

/// <summary>Finds and downloads new releases (GitHub's "latest release" answer). Used by the app's AutoUpdate.</summary>
public static class Updater
{
    /// <summary>The release in GitHub's answer, when it is newer than <paramref name="current"/> and has a checkable installer.</summary>
    public static Update? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var release = doc.RootElement;
        if (release.ValueKind != JsonValueKind.Object || IsTrue(release, "draft") || IsTrue(release, "prerelease"))
            return null;
        if (ParseVersion(Text(release, "tag_name")) is not { } version || version <= Normalize(current))
            return null;
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (Text(asset, "name") is not { } name
                || !name.StartsWith("Ordexa-Setup-", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                continue;
            // GitHub lists "sha256:<hex>" for every uploaded file; without it a broken or swapped download could not be told apart.
            if (Text(asset, "digest") is not { } digest || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                || digest.Length != 7 + 64 || !digest[7..].All(Uri.IsHexDigit))
                continue;
            // https only; plain http just for a stand-in server on this PC (tests/sandbox)
            if (!Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var url)
                || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)))
                continue;
            return new Update(version, url, digest[7..].ToLowerInvariant());
        }
        return null;
    }

    /// <summary>Asks <paramref name="latestRelease"/> for the newest release; null when there is none or it is not newer.</summary>
    public static async Task<Update?> CheckAsync(HttpClient http, Uri latestRelease, Version current, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(latestRelease, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null; // no release published yet
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(ct), current);
    }

    /// <summary>
    /// Downloads the installer into <paramref name="folder"/> (or keeps the copy already there from an earlier "later") and
    /// checks it against the SHA-256; null when the content does not match. Other files in the folder are removed.
    /// </summary>
    public static async Task<string?> DownloadAsync(HttpClient http, Update update, string folder, CancellationToken ct = default)
    {
        var path = Path.Combine(folder, $"Ordexa-Setup-{update.Version}.exe");
        ClearDownloads(folder, keep: path);
        if (File.Exists(path) && await Sha256Async(path, ct) == update.Sha256)
            return path;
        Directory.CreateDirectory(folder);
        var partial = path + ".partial";
        using (var response = await http.GetAsync(update.Installer, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            await using var file = File.Create(partial);
            await response.Content.CopyToAsync(file, ct);
        }
        if (await Sha256Async(partial, ct) != update.Sha256)
        {
            File.Delete(partial);
            return null;
        }
        File.Move(partial, path, overwrite: true);
        return path;
    }

    /// <summary>Removes earlier downloads (an installed, older or unfinished one), except <paramref name="keep"/>.</summary>
    public static void ClearDownloads(string folder, string? keep = null)
    {
        if (!Directory.Exists(folder))
            return;
        foreach (var file in Directory.EnumerateFiles(folder).Where(f => !string.Equals(f, keep, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // still running (the installer itself, right after an update): removed next time
            }
        }
    }

    /// <summary>"v1.2.3" or "1.2.3" as 1.2.3; null for anything else.</summary>
    public static Version? ParseVersion(string? tag) =>
        Version.TryParse(tag?.TrimStart('v', 'V'), out var v) ? Normalize(v) : null;

    // 1.2 and 1.2.0.0 compare equal to 1.2.0
    private static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool IsTrue(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
