using System.IO;
using System.Windows;
using Ordexa.Core;

namespace Ordexa.App;

/// <summary>"Files of this kind, from this folder, go to that destination."</summary>
public partial class RuleDialog : Window
{
    private sealed record Choice<T>(string Label, T Value);

    public SortingRule? Rule { get; private set; }

    public RuleDialog(IReadOnlyList<string> scanFolders, IReadOnlyList<string> destinations)
    {
        InitializeComponent();
        KindBox.ItemsSource = new[] { new Choice<FileCategory?>(L.Get("Rule_AnyKind"), null) }
            .Concat(Enum.GetValues<FileCategory>().Select(c => new Choice<FileCategory?>(L.Get("Category_" + c), c))).ToList();
        FromBox.ItemsSource = new[] { new Choice<string?>(L.Get("Rule_AnyFolder"), null) }
            .Concat(scanFolders.Select(f => new Choice<string?>(FolderLabel(f), f))).ToList();
        ToBox.ItemsSource = destinations.Select(d => new Choice<string>(FolderLabel(d), d)).ToList();
        KindBox.SelectedIndex = FromBox.SelectedIndex = ToBox.SelectedIndex = 0;
        Loaded += (_, _) => KindBox.Focus();
    }

    private static string FolderLabel(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? $"{name}  ({path})" : path;

    private void OnChanged(object sender, RoutedEventArgs e) =>
        OkButton.IsEnabled = ToBox.SelectedItem is not null;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var kind = (KindBox.SelectedItem as Choice<FileCategory?>)?.Value;
        var extensions = ExtensionsBox.Text.Trim();
        var from = (FromBox.SelectedItem as Choice<string?>)?.Value;
        // Neither a kind nor extensions moves every file: allowed only from one folder ("everything in Downloads").
        if (kind is null && SortingRule.ExtensionList(extensions).Count == 0 && from is null)
        {
            Dialogs.MarkInvalid(ExtensionsBox, true);
            Dialogs.Warning(L.Get("Rule_TooBroad"), this);
            return;
        }
        Rule = new SortingRule(kind, extensions.Length > 0 ? extensions : null, from, ((Choice<string>)ToBox.SelectedItem).Value);
        DialogResult = true;
    }
}
