using System.Windows;
using Ordexa.Core;

namespace Ordexa.App;

public partial class BatchRenameWindow : Window
{
    private readonly IReadOnlyList<FileItem> _files;
    private IReadOnlyList<RenamePreview> _preview = [];

    /// <summary>The renames to apply (only rows that change), set when the user clicks Apply.</summary>
    public IReadOnlyList<(string Source, string NewName)> Renames { get; private set; } = [];

    public BatchRenameWindow(IReadOnlyList<FileItem> files)
    {
        InitializeComponent();
        _files = files;
        Loaded += (_, _) =>
        {
            PatternBox.Focus();
            PatternBox.SelectAll();
            Update();
        };
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            Update();
    }

    private void Update()
    {
        var options = new RenameOptions(
            Pattern: PatternBox.Text,
            Find: FindBox.Text,
            Replace: ReplaceBox.Text,
            UseRegex: RegexBox.IsChecked == true,
            Case: (TextCase)CaseBox.SelectedIndex,
            Prefix: PrefixBox.Text,
            Suffix: SuffixBox.Text,
            StartNumber: int.TryParse(StartBox.Text, out var start) ? start : 1);

        _preview = BatchRenamer.Preview(_files, options);
        PreviewGrid.ItemsSource = _preview;

        var problems = _preview.Count(p => p.Error is not null);
        var changes = _preview.Count(p => p.Changed);
        SummaryText.Text = problems > 0 ? L.Format("BatchRename_Problems", problems) : L.Format("BatchRename_Summary", changes);
        ApplyButton.IsEnabled = problems == 0 && changes > 0;
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        Renames = _preview.Where(p => p.Changed).Select(p => (p.SourcePath, p.NewName)).ToList();
        DialogResult = true;
    }
}
