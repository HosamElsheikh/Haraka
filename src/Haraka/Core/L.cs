using System.Globalization;
using System.Text.Json;

namespace Haraka;

/// <summary>
/// Translations. The English text is the key: <c>L.T("Take a break now")</c> returns the Arabic from Lang/ar.json when
/// the interface is in Arabic, and the English otherwise (or when a translation is missing). <c>L.F</c> does the same
/// for texts with values: <c>L.F("Next break in {0} min", n)</c>. A unit test checks that every text used in the code
/// has an Arabic translation with the same placeholders. To add a language: a Lang/xx.json file and an entry in
/// <see cref="Languages"/>.
/// </summary>
public static class L
{
    public static readonly (string Code, string Name)[] Languages = { ("en", "English"), ("ar", "العربية") };

    static Dictionary<string, string> _table = new();

    /// <summary>"en" or "ar".</summary>
    public static string Language { get; private set; } = "en";

    /// <summary>Right-to-left interface (Arabic).</summary>
    public static bool Rtl => Language == "ar";

    /// <summary>Set by the <c>--lang xx</c> switch (previews and checks): wins over the saved setting.</summary>
    internal static string? Forced;

    /// <summary>setting: "" = follow Windows' display language, or a code from <see cref="Languages"/>.</summary>
    public static void Init(string setting)
    {
        setting = Forced ?? setting;
        Language = Languages.Any(l => l.Code == setting) ? setting
                 : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en";
        _table = Language == "en" ? new() : Load(Language);
        if (Rtl && CultureInfo.CurrentCulture.DateTimeFormat.PMDesignator is "PM" or "pm")
        {
            // "12:03 PM" inside Arabic text shows as "PM 12:03"; Arabic's own markers read right: "12:03 م".
            // Only the AM/PM markers change; number and date parsing stay as they were.
            var c = (CultureInfo)CultureInfo.CurrentCulture.Clone();
            c.DateTimeFormat.AMDesignator = "ص";
            c.DateTimeFormat.PMDesignator = "م";
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = c;
        }
    }

    /// <summary>The translation table for a language (English text → translation).</summary>
    internal static Dictionary<string, string> Load(string code)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"Haraka.Lang.{code}.json");
        if (stream is null) return new();
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
    }

    public static string T(string english) =>
        _table.TryGetValue(english, out var t) && t.Length > 0 ? t : english;

    public static string F(string english, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(english), args);

    /// <summary>A day of the week in the interface language.</summary>
    public static string Day(DayOfWeek d) =>
        (Rtl ? CultureInfo.GetCultureInfo("ar-EG") : CultureInfo.CurrentCulture).DateTimeFormat.GetDayName(d);

    /// <summary>Text drawing flags for the interface direction.</summary>
    public static TextFormatFlags Direction => Rtl ? TextFormatFlags.RightToLeft | TextFormatFlags.Right : TextFormatFlags.Left;
}
