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

    /// <summary>
    /// A text with values. A translation may hold one version per plural form, separated by "|", in the order
    /// zero|one|two|few|many|other (Arabic: لا دقائق|دقيقة واحدة|دقيقتان|{0} دقائق|{0} دقيقة|{0} دقيقة); the first
    /// whole-number value picks the form.
    /// </summary>
    public static string F(string english, params object[] args)
    {
        var text = T(english);
        if (text.Contains('|'))
            text = Plural(text, args.FirstOrDefault(a => a is int or long) is { } n ? Convert.ToInt64(n, CultureInfo.InvariantCulture) : null);
        return string.Format(CultureInfo.CurrentCulture, text, args);
    }

    /// <summary>Picks the version for n from "zero|one|two|few|many|other" (no number: "other").</summary>
    internal static string Plural(string forms, long? n)
    {
        var f = forms.Split('|');
        return f.Length == 6 && n is long v ? f[ArabicForm(v)] : f[^1];
    }

    /// <summary>Arabic plural form (Unicode CLDR): 0 zero, 1 one, 2 two, 3–10 few, 11–99 many, else other (by the last two digits).</summary>
    internal static int ArabicForm(long n)
    {
        n = Math.Abs(n);
        long m = n % 100;
        return n == 0 ? 0 : n == 1 ? 1 : n == 2 ? 2 : m is >= 3 and <= 10 ? 3 : m is >= 11 and <= 99 ? 4 : 5;
    }

    /// <summary>A day of the week in the interface language.</summary>
    public static string Day(DayOfWeek d) =>
        (Rtl ? CultureInfo.GetCultureInfo("ar-EG") : CultureInfo.CurrentCulture).DateTimeFormat.GetDayName(d);

    /// <summary>Text drawing flags for the interface direction.</summary>
    public static TextFormatFlags Direction => Rtl ? TextFormatFlags.RightToLeft | TextFormatFlags.Right : TextFormatFlags.Left;
}
