using System.Media;

namespace Haraka;

public enum SoundCue { BreakStart, NextExercise, SwitchSides, BreakEnd, Prayer, PrayerQuiet }

/// <summary>
/// Short notification tunes, synthesized in memory so there are no sound files to ship.
/// Each theme plays the same little melodies with a different instrument.
/// </summary>
public static class Sounds
{
    public static readonly string[] Themes = { "Chimes", "Bells", "Marimba", "Soft", "Arcade", "Windows", "Off" };
    public const string DefaultTheme = "Chimes";

    public static string Theme { get; set; } = DefaultTheme;

    /// <summary>Tests and the day simulator: no sound at all (the athan included).</summary>
    public static bool Silent { get; set; }

    const int Rate = 44100;
    static readonly Dictionary<(string, SoundCue), byte[]> Cache = new();
    static SoundPlayer? _player;      // kept alive while it plays
    static MemoryStream? _stream;

    // (semitones above A4, start time s, length s)
    static (int note, float at, float len)[] Melody(SoundCue cue) => cue switch
    {
        SoundCue.BreakStart   => new[] { (3, 0f, 0.5f), (7, 0.14f, 0.5f), (10, 0.28f, 0.8f) },               // C E G: "time to move"
        SoundCue.NextExercise => new[] { (10, 0f, 0.35f), (15, 0.12f, 0.6f) },                                // G → C: "next"
        SoundCue.SwitchSides  => new[] { (7, 0f, 0.3f), (7, 0.2f, 0.45f) },                                  // E E: "switch"
        SoundCue.BreakEnd     => new[] { (15, 0f, 0.5f), (10, 0.16f, 0.5f), (7, 0.32f, 0.5f), (3, 0.48f, 1.1f) }, // C G E C: "done"
        SoundCue.Prayer       => new[] { (0, 0f, 1.6f), (3, 1.0f, 1.6f), (7, 2.0f, 1.8f), (3, 3.2f, 1.6f), (0, 4.2f, 3.0f) },     // slow bell phrase
        SoundCue.PrayerQuiet  => new[] { (0, 0f, 1.4f), (3, 0.9f, 1.8f) },                                                     // its first two bells
        _ => Array.Empty<(int, float, float)>(),
    };

    /// <summary>
    /// The fallback prayer chime (slow bells) when no athan recording is set. quiet (in a meeting): just the first two bells,
    /// at about a third of the volume. Plays whatever the tune theme is, even "Off": the athan setting decides.
    /// </summary>
    public static void PlayPrayerChime(bool quiet = false) => PlayRendered("Bells", quiet ? SoundCue.PrayerQuiet : SoundCue.Prayer);

    /// <summary>Soft chime when the azkar card appears; follows the tune theme (silent when it is "Off").</summary>
    public static void PlayAzkarChime()
    {
        if (Theme != "Off") PlayRendered("Soft", SoundCue.NextExercise);
    }

    static void PlayRendered(string theme, SoundCue cue)
    {
        if (Silent) return;
        try
        {
            if (!Cache.TryGetValue((theme, cue), out var wav))
                Cache[(theme, cue)] = wav = Render(theme, cue);
            _player?.Stop();
            _player?.Dispose();
            _stream?.Dispose();
            _stream = new MemoryStream(wav);
            _player = new SoundPlayer(_stream);
            _player.Play();
        }
        catch { /* no audio device etc.: sounds are a nice-to-have */ }
    }

    public static void Play(SoundCue cue) => Play(Theme, cue);

    public static void Play(string theme, SoundCue cue)
    {
        if (Silent) return;
        try
        {
            switch (theme)
            {
                case "Off": return;
                case "Windows":
                    (cue switch
                    {
                        SoundCue.BreakStart => SystemSounds.Asterisk,
                        SoundCue.BreakEnd => SystemSounds.Exclamation,
                        _ => SystemSounds.Beep,
                    }).Play();
                    return;
            }

            if (!Cache.TryGetValue((theme, cue), out var wav))
                Cache[(theme, cue)] = wav = Render(theme, cue);

            _player?.Stop();
            _player?.Dispose();
            _stream?.Dispose();
            _stream = new MemoryStream(wav);
            _player = new SoundPlayer(_stream);
            _player.Play(); // async
        }
        catch { /* no audio device etc.: sounds are a nice-to-have */ }
    }

    static byte[] Render(string theme, SoundCue cue)
    {
        var notes = Melody(cue);
        int octaveShift = theme switch { "Soft" => -12, "Arcade" => 0, "Bells" => 12, _ => 0 };
        float gap = theme == "Arcade" ? 0.75f : 1f; // arcade is a bit snappier
        float total = notes.Max(n => n.at * gap + n.len) + 0.1f;
        var buf = new float[(int)(total * Rate)];

        foreach (var (note, at, len) in notes)
        {
            double f = 440 * Math.Pow(2, (note + octaveShift) / 12.0);
            int start = (int)(at * gap * Rate), n = (int)(len * Rate);
            for (int i = 0; i < n && start + i < buf.Length; i++)
            {
                double t = (double)i / Rate;
                buf[start + i] += (float)Voice(theme, f, t, len);
            }
        }

        // Normalize so every theme is about equally loud, and not too loud.
        float peak = buf.Max(MathF.Abs);
        float gain = peak > 0 ? (cue == SoundCue.PrayerQuiet ? 0.14f : 0.42f) / peak : 0;
        return ToWav(buf, gain);
    }

    static double Voice(string theme, double f, double t, double len)
    {
        double w = 2 * Math.PI * f * t;
        double attack = Math.Min(1, t / 0.005);
        double tail = Math.Min(1, (len - t) / 0.03); // avoid clicks at the end of a note
        switch (theme)
        {
            case "Bells": // inharmonic partials, long ring
                return attack * tail * Math.Exp(-t * 3.2) *
                       (Math.Sin(w) + 0.5 * Math.Sin(w * 2.76) * Math.Exp(-t * 4) + 0.25 * Math.Sin(w * 5.4) * Math.Exp(-t * 8));
            case "Marimba": // woody, fast decay
                return attack * tail * (Math.Sin(w) * Math.Exp(-t * 9) + 0.35 * Math.Sin(w * 4) * Math.Exp(-t * 30));
            case "Soft": // slow swell, pure tone
                double swell = Math.Min(1, t / 0.06);
                return swell * tail * Math.Exp(-t * 3) * (Math.Sin(w) + 0.1 * Math.Sin(2 * w));
            case "Arcade": // square wave blips
                return attack * tail * Math.Exp(-t * 5) * 0.5 * Math.Sign(Math.Sin(w));
            default: // "Chimes": clean sine with a little shimmer
                return attack * tail * Math.Exp(-t * 4.5) * (Math.Sin(w) + 0.3 * Math.Sin(2 * w) * Math.Exp(-t * 6));
        }
    }

    // ---------- water reminder ----------

    static byte[]? _water;

    /// <summary>The water sound as a WAV file (for --water-sound).</summary>
    public static byte[] WaterWav() => _water ??= RenderWater();

    /// <summary>
    /// The drink-water sound: three droplets ("plink - plink - bloop") and a soft bubbly tail, about 1.4 s.
    /// Deliberately ignores the tune theme (including "Off"): it should always sound like water. Whether it plays is
    /// decided by the separate water-sound setting at the call site.
    /// </summary>
    public static void PlayWater()
    {
        if (Silent) return;
        try
        {
            var wav = WaterWav();
            _player?.Stop();
            _player?.Dispose();
            _stream?.Dispose();
            _stream = new MemoryStream(wav);
            _player = new SoundPlayer(_stream);
            _player.Play(); // async
        }
        catch { /* no audio device etc.: sounds are a nice-to-have */ }
    }

    /// <summary>
    /// A drop hitting water traps a small air bubble. The bubble rings like a damped sine at its Minnaert frequency
    /// (frequency x radius ≈ 3 m/s) and its pitch rises quickly as it settles toward the surface. That rising,
    /// fast-decaying sine is what makes a drip sound like water rather than a bell (none of the tune themes glide).
    /// Parameters after van den Doel's bubble model and Farnell's "Designing Sound" (Practicals 12-13).
    /// </summary>
    static byte[] RenderWater()
    {
        const float total = 1.40f;
        var buf = new float[(int)(total * Rate)];

        // (start s, start Hz, end Hz, glide time-constant s, decay time-constant s, level)
        (float at, double f0, double f1, double glide, double tau, float level)[] drops =
        {
            (0.00f, 650, 1400, 0.022, 0.055, 0.85f), // "plink"
            (0.20f, 850, 1700, 0.018, 0.045, 0.65f), // smaller, higher drop
            (0.46f, 520, 1150, 0.028, 0.075, 1.00f), // bigger, lower "bloop"
        };
        foreach (var d in drops) Bubble(buf, d.at, d.f0, d.f1, d.glide, d.tau, d.level);

        // Soft tail of tiny bubbles: higher, quieter, shorter. Fixed seed, so it sounds the same every time.
        var rng = new Random(7);
        for (int i = 0; i < 8; i++)
        {
            float at = 0.64f + i * 0.07f + (float)rng.NextDouble() * 0.03f;
            double f0 = 1500 + rng.NextDouble() * 1100;
            double tau = 0.012 + rng.NextDouble() * 0.010;
            Bubble(buf, at, f0, f0 * 1.5, 0.010, tau, 0.15f * (1 - i / 10f));
        }

        float peak = buf.Max(MathF.Abs);
        return ToWav(buf, peak > 0 ? 0.40f / peak : 0);
    }

    /// <summary>One bubble: a sine whose pitch glides up from f0 towards f1, with an exponential decay.</summary>
    static void Bubble(float[] buf, float at, double f0, double f1, double glide, double tau, float level)
    {
        int start = (int)(at * Rate);
        double len = Math.Min(0.45, tau * 8);        // e^-8 is inaudible; cap long ones
        int n = (int)(len * Rate);
        double rise = 0.1 / tau;                     // van den Doel: slow rise sigma = xi * decay rate, xi ≈ 0.1
        double phase = 0;
        for (int i = 0; i < n && start + i < buf.Length; i++)
        {
            double t = (double)i / Rate;
            double f = (f1 - (f1 - f0) * Math.Exp(-t / glide)) * (1 + rise * t); // fast "bloop" glide + slow rise
            phase += 2 * Math.PI * f / Rate;         // integrate phase so the chirp is clean
            double env = Math.Min(1, t / 0.002)      // 2 ms soft attack
                       * Math.Exp(-t / tau)          // bubble damping
                       * Math.Min(1, (len - t) / 0.005); // 5 ms fade at the cut, no click
            buf[start + i] += (float)(level * env * Math.Sin(phase));
        }
    }

    static byte[] ToWav(float[] samples, float gain)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        int dataLen = samples.Length * 2;
        bw.Write("RIFF"u8.ToArray()); bw.Write(36 + dataLen); bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray()); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
        bw.Write(Rate); bw.Write(Rate * 2); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8.ToArray()); bw.Write(dataLen);
        foreach (var x in samples) bw.Write((short)Math.Clamp(x * gain * 32767, -32767, 32767));
        bw.Flush();
        return ms.ToArray();
    }
}
