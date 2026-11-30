using CommunityToolkit.Mvvm.ComponentModel;
using Ordexa.Core;

namespace Ordexa.App;

/// <summary>A folder the user asked Ordexa to organize.</summary>
public sealed partial class ScanFolderItem : ObservableObject
{
    public ScanFolderItem(string path, bool includeSubfolders = true)
    {
        Path = path;
        IncludeSubfolders = includeSubfolders;
    }

    public string Path { get; }

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; }

    // What a screen reader says for the folder (otherwise the type name).
    public override string ToString() => Path;
}

/// <summary>An entry of the category list; <see cref="Count"/> follows the search box.</summary>
public sealed partial class CategoryFilter(FileCategory? value) : ObservableObject
{
    public FileCategory? Value { get; } = value;

    [ObservableProperty]
    public partial int Count { get; set; }

    // What a screen reader says for the sidebar item (otherwise the type name).
    public override string ToString() => L.Get(Value is { } c ? "Category_" + c : "Category_All");
}

public enum Cleanup { Duplicates, Large, Old }

/// <summary>An entry of the "Clean up" list: narrows the file list to files worth a look; <see cref="Count"/> is null until known.</summary>
public sealed partial class CleanupFilter(Cleanup kind) : ObservableObject
{
    public const long LargeBytes = 100L * 1024 * 1024;
    public const int OldDays = 90;

    public Cleanup Kind { get; } = kind;

    public string Label => L.Get("Cleanup_" + Kind);

    public string Glyph => Kind switch
    {
        Cleanup.Duplicates => "", // Copy
        Cleanup.Large => "",      // HardDrive
        _ => "",                  // Recent
    };

    [ObservableProperty]
    public partial int? Count { get; set; }

    // What a screen reader says for the item (otherwise the type name).
    public override string ToString() => Label;
}
