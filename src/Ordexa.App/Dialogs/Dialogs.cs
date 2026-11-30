using System.Windows;
using Microsoft.Win32;

namespace Ordexa.App;

/// <summary>Message boxes and pickers, always owned by the main window.</summary>
internal static class Dialogs
{
    private static Window Owner => Application.Current.MainWindow;

    // Ordexa's own dark message box (MessageDialog), not Windows' light one.
    public static bool Confirm(string message, bool warning = false) =>
        MessageDialog.Show(Owner, message, warning ? MessageKind.Warning : MessageKind.Question, yesNo: true);

    public static void Info(string message) => MessageDialog.Show(Owner, message, MessageKind.Information, yesNo: false);

    public static void Error(string message) => MessageDialog.Show(Owner, message, MessageKind.Error, yesNo: false);

    public static void Warning(string message, Window owner) => MessageDialog.Show(owner, message, MessageKind.Warning, yesNo: false);

    /// <summary>Red outline (thicker at the bottom) on a field whose value has a problem.</summary>
    public static void MarkInvalid(System.Windows.Controls.Control field, bool invalid)
    {
        if (invalid)
        {
            field.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "Ordexa.Danger");
            field.BorderThickness = new Thickness(1, 1, 1, 2);
        }
        else
        {
            field.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
            field.ClearValue(System.Windows.Controls.Control.BorderThicknessProperty);
        }
    }

    public static string[] PickFolders(bool multiple, string? initial = null)
    {
        var dialog = new OpenFolderDialog { Multiselect = multiple, InitialDirectory = initial ?? "" };
        return dialog.ShowDialog(Owner) == true ? dialog.FolderNames : [];
    }

    /// <summary>Asks for a single line of text; <paramref name="validate"/> returns an error message or null.</summary>
    public static string? Prompt(string title, string label, string initial, Func<string, string?> validate, int selectLength = -1)
    {
        var dialog = new InputDialog(title, label, initial, validate, selectLength) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }
}
