using System.IO;
using System.Windows;
using Ordexa.Core;

namespace Ordexa.App;

public partial class ConflictDialog : Window
{
    private ConflictChoice _choice = ConflictChoice.Skip;

    private ConflictDialog(string target)
    {
        InitializeComponent();
        MessageText.Text = L.Format("Conflict_Message", Path.GetFileName(target), Path.GetDirectoryName(target) ?? "");
        FileGlyph.Text = CategoryGlyphConverter.For(FileCategorizer.FromExtension(Path.GetExtension(target)));
        FileNameText.Text = Path.GetFileName(target);
        FolderText.Text = Path.GetDirectoryName(target) ?? "";
    }

    public static (ConflictChoice Choice, bool ApplyToAll) Ask(string target)
    {
        var dialog = new ConflictDialog(target) { Owner = Application.Current.MainWindow };
        dialog.ShowDialog();
        return (dialog._choice, dialog.ApplyToAll.IsChecked == true);
    }

    private void Choose(ConflictChoice choice)
    {
        _choice = choice;
        DialogResult = true;
    }

    private void OnReplace(object sender, RoutedEventArgs e) => Choose(ConflictChoice.Replace);
    private void OnKeepBoth(object sender, RoutedEventArgs e) => Choose(ConflictChoice.KeepBoth);
    private void OnSkip(object sender, RoutedEventArgs e) => Choose(ConflictChoice.Skip);
}
