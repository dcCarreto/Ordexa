using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Ordexa.Core;

namespace Ordexa.App;

/// <summary>New versions from the project's GitHub releases: found, downloaded and checked here; MainWindow asks before installing.</summary>
internal static class AutoUpdate
{
    // "owner/name", written into the app by the release build (.github/workflows/release.yml); local builds have none and never check.
    private static readonly string? Repository = typeof(AutoUpdate).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value;

    public static Version Current => Updater.ParseVersion(typeof(AutoUpdate).Assembly.GetName().Version?.ToString()) ?? new Version(1, 0, 0);

    private static Uri? Source =>
        // tests/sandbox points this at a stand-in for GitHub on the same PC (and only there: other addresses are ignored)
        Uri.TryCreate(Environment.GetEnvironmentVariable("ORDEXA_UPDATE_URL"), UriKind.Absolute, out var test) && test.IsLoopback ? test
        : Repository is { Length: > 0 } repo ? new Uri($"https://api.github.com/repos/{repo}/releases/latest")
        : null;

    /// <summary>The downloaded and checked installer of a newer version; null when there is none, or offline, or not set up.</summary>
    public static async Task<(Version Version, string Installer)?> FindAsync()
    {
        if (Source is not { } source)
            return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Ordexa", Current.ToString())); // GitHub refuses requests without one
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            if (await Updater.CheckAsync(http, source, Current) is not { } update)
            {
                Updater.ClearDownloads(AppPaths.Updates); // up to date: the installer of the last update is not needed any more
                return null;
            }
            return await Updater.DownloadAsync(http, update, AppPaths.Updates) is { } path ? (update.Version, path) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null; // offline or GitHub unreachable: tried again later
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            App.Log(ex);
            return null;
        }
    }

    /// <summary>
    /// Starts the installer: it waits for this Ordexa to close, updates without the wizard (progress only) and opens Ordexa again
    /// (/UPDATE=1, installer\Ordexa.iss). Null when started, otherwise why not.
    /// </summary>
    public static string? Install(string installer)
    {
        try
        {
            Process.Start(new ProcessStartInfo(installer, "/SILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE=1") { UseShellExecute = true });
            return null;
        }
        catch (Win32Exception ex)
        {
            return ex.Message;
        }
    }
}
