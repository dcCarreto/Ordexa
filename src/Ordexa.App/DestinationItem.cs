using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ordexa.App;

/// <summary>A user-defined destination folder; its display name is the folder's own name.</summary>
public sealed partial class DestinationItem : ObservableObject
{
    public DestinationItem(string path)
    {
        Path = path;
        Exists = Directory.Exists(path);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    public partial string Path { get; set; }

    [ObservableProperty]
    public partial bool Exists { get; set; }

    /// <summary>Files are being dragged over this destination (view state for the drop highlight).</summary>
    [ObservableProperty]
    public partial bool IsDragOver { get; set; }

    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } name ? name : Path;

    public void RefreshExists() => Exists = Directory.Exists(Path);

    // What a screen reader says for the card (otherwise the type name).
    public override string ToString() => Path;
}
