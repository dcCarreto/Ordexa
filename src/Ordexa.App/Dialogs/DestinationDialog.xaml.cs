using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ordexa.Core;

namespace Ordexa.App;

/// <summary>Lets the user choose where a destination folder lives and what it is called.</summary>
public partial class DestinationDialog : Window
{
    private readonly Func<string, string?> _validatePath;

    public string FullPath => Path.Combine(LocationBox.Text.Trim(), NameBox.Text.Trim());

    /// <param name="validatePath">Returns why a full destination path is not allowed, or null.</param>
    public DestinationDialog(Func<string, string?> validatePath)
    {
        InitializeComponent();
        _validatePath = validatePath;
        Loaded += (_, _) => LocationBox.Focus();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        if (Dialogs.PickFolders(false, LocationBox.Text) is [var folder])
            LocationBox.Text = folder;
    }

    private void OnChanged(object sender, TextChangedEventArgs e)
    {
        var location = LocationBox.Text.Trim();
        var name = NameBox.Text.Trim();
        string? error = null;
        if (location.Length > 0)
            error = LocationError(location);
        var locationBad = error is not null;
        if (error is null && location.Length > 0 && name.Length > 0)
            error = BatchRenamer.Validate(name) ?? _validatePath(FullPath);

        var ready = error is null && location.Length > 0 && name.Length > 0;
        ResultText.Text = ready ? L.Format(Directory.Exists(FullPath) ? "Destination_WillUse" : "Destination_WillCreate", FullPath) : "";
        ErrorText.Text = error ?? "";
        Dialogs.MarkInvalid(LocationBox, locationBad);
        Dialogs.MarkInvalid(NameBox, error is not null && !locationBad);
        OkButton.IsEnabled = ready;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;

    // Catches what would only fail when the folder is created: bad characters, a missing drive, a file in the way.
    private static string? LocationError(string location)
    {
        if (!Path.IsPathFullyQualified(location))
            return L.Get("Destination_ErrorLocation");
        var root = Path.GetPathRoot(location)!;
        if (location[root.Length..].Split('\\', '/').Any(part => part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            return L.Get("Destination_ErrorCharacters");
        // shortcut: network paths are not probed (an unreachable server would freeze typing); they fail on Save with a message.
        if (root.StartsWith(@"\\"))
            return null;
        if (!Directory.Exists(root))
            return L.Format("Destination_ErrorDrive", root);
        for (var path = location.TrimEnd('\\', '/'); path.Length > root.Length; path = Path.GetDirectoryName(path)!)
        {
            if (File.Exists(path))
                return L.Format("Destination_ErrorFile", path);
            if (Directory.Exists(path))
                break;
        }
        return null;
    }
}
