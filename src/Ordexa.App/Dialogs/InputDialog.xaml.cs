using System.Windows;
using System.Windows.Controls;

namespace Ordexa.App;

public partial class InputDialog : Window
{
    private readonly Func<string, string?> _validate;

    public string Value => ValueBox.Text.Trim();

    public InputDialog(string title, string label, string initial, Func<string, string?> validate, int selectLength)
    {
        InitializeComponent();
        _validate = validate;
        Title = title;
        LabelText.Text = label;
        ValueBox.Text = initial;
        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.Select(0, selectLength < 0 ? initial.Length : selectLength);
        };
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        var error = _validate(Value);
        ErrorText.Text = error ?? "";
        Dialogs.MarkInvalid(ValueBox, error is not null);
        OkButton.IsEnabled = error is null;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
