using System.Globalization;
using System.IO;
using System.Windows.Data;
using Ordexa.Core;

namespace Ordexa.App;

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is long b ? L.Size(b) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

// WPF's StringFormat ignores the user's custom Windows date format; CurrentCulture includes it.
public sealed class DateTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DateTime d ? d.ToString("g", CultureInfo.CurrentCulture) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class CategoryLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is FileCategory c ? L.Get("Category_" + c) : L.Get("Category_All");
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

// Segoe Fluent Icons glyph per category (sidebar, file list, conflict dialog). null = "All".
public sealed class CategoryGlyphConverter : IValueConverter
{
    public static string For(FileCategory? category) => category switch
    {
        null => "",                       // ViewAll
        FileCategory.Documents => "",     // Document
        FileCategory.Spreadsheets => "",  // Calculator
        FileCategory.Presentations => "", // SlideShow
        FileCategory.Pdf => "",           // PDF
        FileCategory.Images => "",        // Photo
        FileCategory.Audio => "",         // Audio
        FileCategory.Video => "",         // Video
        FileCategory.Archives => "",      // ZipFolder
        FileCategory.Installers => "",    // Package
        _ => "",                          // Page
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => For(value as FileCategory?);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class FolderNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string path && Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : value;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

// Destination card index → its keyboard shortcut ("Ctrl+1"…"Ctrl+9"; none after the ninth).
public sealed class ShortcutConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int i and < 9 ? $"Ctrl+{i + 1}" : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

// Sidebar line for a rule: "PDF from Downloads → Invoices".
public sealed class RuleSummaryConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SortingRule rule)
            return "";
        var extensions = string.Join(" ", SortingRule.ExtensionList(rule.Extensions));
        var what = rule.Category is { } c
            ? extensions.Length > 0 ? $"{L.Get("Category_" + c)} ({extensions})" : L.Get("Category_" + c)
            : extensions.Length > 0 ? extensions : L.Get("Rule_AnyFile");
        var from = string.IsNullOrEmpty(rule.FromFolder) ? "" : L.Format("Rule_SummaryFrom", Name(rule.FromFolder));
        return L.Format("Rule_Summary", what, from, Name(rule.Destination));
    }

    private static string Name(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
