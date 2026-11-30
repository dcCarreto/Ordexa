using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ordexa.Core;

namespace Ordexa.App;

/// <summary>Language, start with Windows, keep running in the notification area, update checks, data folder. Save writes them.</summary>
public partial class SettingsDialog : Window
{
    private readonly AppSettings _settings;

    public SettingsDialog(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        // no saved language yet: the one the window is showing now
        var language = settings.Language ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? "pt-BR" : "en");
        LanguageBox.SelectedItem = LanguageBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == language) ?? LanguageBox.Items[0];
        StartWithWindowsBox.IsChecked = Tray.StartsWithWindows;
        KeepRunningBox.IsChecked = settings.CloseToTray ?? true;
        UpdatesBox.IsChecked = settings.CheckForUpdates ?? true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        _settings.Language = (string)((ComboBoxItem)LanguageBox.SelectedItem).Tag;
        _settings.CloseToTray = KeepRunningBox.IsChecked == true;
        _settings.CheckForUpdates = UpdatesBox.IsChecked == true;
        if (Tray.StartsWithWindows != (StartWithWindowsBox.IsChecked == true))
            Tray.StartsWithWindows = StartWithWindowsBox.IsChecked == true;
        DialogResult = true;
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(AppPaths.Settings)!;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }
}
