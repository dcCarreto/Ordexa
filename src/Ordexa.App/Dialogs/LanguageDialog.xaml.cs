using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Ordexa.App;

public partial class LanguageDialog : Window
{
    private string? _choice;

    private LanguageDialog()
    {
        InitializeComponent();
        // Enter picks the Windows language
        var suggested = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? PortugueseButton : EnglishButton;
        suggested.IsDefault = true;
        Loaded += (_, _) => suggested.Focus();
    }

    /// <summary>"en" or "pt-BR"; null when the window was closed without choosing.</summary>
    public static string? Ask()
    {
        var dialog = new LanguageDialog();
        dialog.ShowDialog();
        return dialog._choice;
    }

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        _choice = (string)((Button)sender).Tag;
        DialogResult = true;
    }
}
