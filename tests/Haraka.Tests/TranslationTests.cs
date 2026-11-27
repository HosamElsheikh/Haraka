using System.Text.Json;
using System.Text.RegularExpressions;

namespace Haraka.Tests;

/// <summary>Every text the app shows has an Arabic translation, with the same {0}-style placeholders.</summary>
public sealed class TranslationTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Haraka.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Haraka.sln not found above the test folder");
    }

    /// <summary>The first argument of every L.T("…") and L.F("…") in the app's source.</summary>
    static IEnumerable<string> KeysInCode()
    {
        var call = new Regex(@"\bL\.[TF]\(\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Haraka"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            foreach (Match m in call.Matches(File.ReadAllText(file)))
                yield return Regex.Unescape(m.Groups[1].Value);
        }
    }

    /// <summary>Texts that come from data and are translated where they're shown.</summary>
    static IEnumerable<string> KeysInData()
    {
        foreach (var e in Exercises.Catalog) { yield return e.Name; yield return e.Instructions; }
        foreach (var l in Ladders.All) yield return l.Family;
        foreach (var (_, name, unlocks) in GearInfo.Items) { yield return name; yield return unlocks; }
        foreach (var p in Enum.GetNames<Prayer>()) yield return p;
        foreach (var m in PrayerTimes.Methods) yield return m.Name;
        foreach (var t in Sounds.Themes) yield return t;
        foreach (var f in new[] { "Really easy", "Okay", "Hard" }) yield return f;   // the "how did it feel?" buttons
    }

    static readonly Regex Placeholder = new(@"\{\d+\}", RegexOptions.Compiled);

    [Fact]
    public void Every_text_has_an_Arabic_translation_with_the_same_placeholders()
    {
        var arabic = L.Load("ar");
        var keys = KeysInCode().Concat(KeysInData()).Distinct().ToList();
        var missing = keys.Where(k => !arabic.TryGetValue(k, out var t) || string.IsNullOrWhiteSpace(t)).ToList();
        var badPlaceholders = keys.Where(k => arabic.TryGetValue(k, out var t) && t.Length > 0 &&
            !Placeholder.Matches(k).Select(x => x.Value).OrderBy(x => x).SequenceEqual(Placeholder.Matches(t).Select(x => x.Value).OrderBy(x => x)))
            .ToList();

        if (missing.Count > 0)   // for the translator: the exact missing texts
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "haraka-missing-ar.json"),
                JsonSerializer.Serialize(missing.ToDictionary(k => k, _ => ""), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        Assert.True(missing.Count == 0, $"{missing.Count} texts have no Arabic translation, e.g.: {string.Join(" | ", missing.Take(5))}");
        Assert.True(badPlaceholders.Count == 0, $"placeholders differ in: {string.Join(" | ", badPlaceholders.Take(5))}");
    }

    [Fact]
    public void The_Arabic_file_has_no_leftover_entries()
    {
        var keys = KeysInCode().Concat(KeysInData()).ToHashSet();
        var unused = L.Load("ar").Keys.Where(k => !keys.Contains(k)).ToList();
        Assert.True(unused.Count == 0, $"{unused.Count} translations are no longer used, e.g.: {string.Join(" | ", unused.Take(5))}");
    }

    [Fact]
    public void English_is_the_fallback_for_unknown_text()
    {
        L.Init("en");
        Assert.Equal("Something new", L.T("Something new"));
        Assert.Equal("3 apples", L.F("{0} apples", 3));
    }
}
