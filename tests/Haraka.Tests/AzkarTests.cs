using System.Security.Cryptography;
using System.Text;

namespace Haraka.Tests;

/// <summary>The azkar must stay exactly as on islambook.com/ar/azkr/1 and /2, character for character.</summary>
public sealed class AzkarTests
{
    // Exact (not normalized) checksums: the Quran font needs the site's own forms, e.g. alef + separate madda
    // (U+0627 U+0653) in the Quran verses rather than the combined آ (U+0622), and shadda before its vowel.
    static string SetHash(IReadOnlyList<Dhikr> set)
    {
        var sb = new StringBuilder();
        foreach (var d in set)
            sb.Append(string.Join('\u0001', d.Arabic, d.Source, d.Virtue)).Append('\u0001').Append(d.Count).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    [Fact] public void Morning_has_31_azkar() => Assert.Equal(31, AzkarData.Morning.Count);
    [Fact] public void Evening_has_30_azkar() => Assert.Equal(30, AzkarData.Evening.Count);

    [Fact]
    public void Morning_text_is_identical_to_the_site() =>
        Assert.Equal("6828f849531eb6d9826bddca537f6700916171c72ade141b015f4feb1f9b1223", SetHash(AzkarData.Morning));

    [Fact]
    public void Evening_text_is_identical_to_the_site() =>
        Assert.Equal("21cca8336ac1ff907c2e348fc8250762887fd30b418c780b046c5a3675a4e025", SetHash(AzkarData.Evening));

    [Fact]
    public void Ayat_al_Kursi_uses_alef_plus_madda_mark()
    {
        var kursi = AzkarData.Morning[0].Arabic;
        Assert.DoesNotContain((char)0x0622, kursi);
        Assert.Equal(4, kursi.Count(ch => ch == (char)0x0653));
    }

    [Fact]
    public void Reader_draws_every_alef_madda_so_lam_alef_joins() =>
        Assert.All(AzkarData.Morning.Concat(AzkarData.Evening),
            d => Assert.DoesNotContain((char)0x0622, AzkarForm.ForQuranFont(d.Arabic + d.Source + d.Virtue)));

    [Fact] public void Quran_font_loads() => Assert.Equal("KFGQPC HAFS Uthmanic Script", QuranFont.Family?.Name);
}
