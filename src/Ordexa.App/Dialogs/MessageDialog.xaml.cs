using System.Media;
using System.Windows;

namespace Ordexa.App;

public enum MessageKind { Question, Warning, Information, Error }

public partial class MessageDialog : Window
{
    private MessageDialog(string message, MessageKind kind, bool yesNo)
    {
        InitializeComponent();
        MessageText.Text = message;
        (KindIcon.Text, var color) = kind switch
        {
            MessageKind.Warning => ("\uE7BA", "Ordexa.Warning"),
            MessageKind.Error => ("\uEA39", "Ordexa.Danger"),
            MessageKind.Information => ("\uE946", "Ordexa.Accent"),
            _ => ("\uE9CE", "Ordexa.Accent"),
        };
        KindIcon.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, color);
        YesButton.Visibility = NoButton.Visibility = yesNo ? Visibility.Visible : Visibility.Collapsed;
        OkButton.Visibility = yesNo ? Visibility.Collapsed : Visibility.Visible;
        // like Windows' box: in a question, No (the safe answer) is what Enter and Esc give
        var answer = yesNo ? NoButton : OkButton;
        answer.IsDefault = answer.IsCancel = true;
        Loaded += (_, _) => answer.Focus();
        (kind switch { MessageKind.Error => SystemSounds.Hand, MessageKind.Warning => SystemSounds.Exclamation, MessageKind.Question => SystemSounds.Question, _ => SystemSounds.Asterisk }).Play();
    }

    /// <summary>Shows the message; true when the answer was Yes. Without a visible owner it is centred on the screen.</summary>
    public static bool Show(Window? owner, string message, MessageKind kind, bool yesNo)
    {
        var dialog = new MessageDialog(message, kind, yesNo);
        if (owner is { IsVisible: true })
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true;
    }

    private void OnYes(object sender, RoutedEventArgs e) => DialogResult = true;
}
