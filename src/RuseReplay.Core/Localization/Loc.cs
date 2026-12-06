using System.Globalization;

namespace RuseReplay.Core.Localization;

/// <summary>The languages the tools can show.</summary>
public enum AppLanguage
{
    German,
    English,
}

/// <summary>A text in both languages. Turns into the current language when shown.</summary>
public readonly record struct LText(string De, string En)
{
    public string Text => Loc.T(De, En);

    public override string ToString() => Text;

    public static implicit operator LText((string De, string En) t) => new(t.De, t.En);

    /// <summary>A text that reads the same in both languages, such as a raw field name.</summary>
    public static LText Same(string text) => new(text, text);
}

/// <summary>
/// The current language. Every text in the tools is written in German and English side by side
/// and picked with <see cref="T"/> when it is shown.
/// </summary>
public static class Loc
{
    private static AppLanguage _language = Detect(CultureInfo.CurrentUICulture);

    /// <summary>Raised after the language changed.</summary>
    public static event EventHandler? Changed;

    public static AppLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            _language = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    public static bool IsGerman => _language == AppLanguage.German;

    /// <summary>Picks the German or the English text.</summary>
    public static string T(string de, string en) => IsGerman ? de : en;

    /// <summary>Number and date format: the user's own one when it matches the language, otherwise a standard one.</summary>
    public static CultureInfo Culture
    {
        get
        {
            var current = CultureInfo.CurrentCulture;
            string want = Code(_language);
            if (current.TwoLetterISOLanguageName == want) return current;
            return CultureInfo.GetCultureInfo(IsGerman ? "de-DE" : "en-US");
        }
    }

    /// <summary>German for German Windows, English for everything else.</summary>
    public static AppLanguage Detect(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName == "de" ? AppLanguage.German : AppLanguage.English;

    public static string Code(AppLanguage language) => language == AppLanguage.German ? "de" : "en";

    public static string NativeName(AppLanguage language) => language == AppLanguage.German ? "Deutsch" : "English";

    /// <summary>Reads "de", "en", "deutsch", "german", "englisch", "english" and culture names like "de-AT".</summary>
    public static bool TryParse(string? text, out AppLanguage language)
    {
        language = AppLanguage.English;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim().ToLowerInvariant();
        if (s is "de" or "ger" or "deu" or "deutsch" or "german" || s.StartsWith("de-", StringComparison.Ordinal) || s.StartsWith("de_", StringComparison.Ordinal))
        {
            language = AppLanguage.German;
            return true;
        }
        if (s is "en" or "eng" or "english" or "englisch" || s.StartsWith("en-", StringComparison.Ordinal) || s.StartsWith("en_", StringComparison.Ordinal))
        {
            language = AppLanguage.English;
            return true;
        }
        return false;
    }
}
