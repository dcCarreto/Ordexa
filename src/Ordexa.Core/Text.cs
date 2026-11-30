using System.Globalization;

namespace Ordexa.Core;

/// <summary>Messages from Core in the app's language: Portuguese when the app runs in Portuguese, English otherwise.</summary>
internal static class Text
{
    public static string Pick(string english, string portuguese) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? portuguese : english;
}
