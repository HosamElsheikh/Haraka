namespace Haraka;

/// <summary>
/// Pelvic-floor (kegel) ladder, after NHS and North Bristol NHS physiotherapy guidance: slow squeezes held a few
/// seconds with full relaxation between them, building to ten 10-second holds, each set finished with quick
/// squeezes; practise sitting first, then standing. Results take months, so this ladder moves slowly.
/// </summary>
public static class KegelMoves
{
    const float Rest = 5f;      // relax between slow holds (NBT leaflet: 5 s)
    const float Flick = 1f;     // one quick squeeze-and-release per second

    public static readonly Exercise K1 = Kegel("Kegels: 5 × 3 s", hold: 3, reps: 5, fast: 5, standing: false);
    public static readonly Exercise K2 = Kegel("Kegels: 10 × 3 s", hold: 3, reps: 10, fast: 10, standing: false);
    public static readonly Exercise K3 = Kegel("Kegels: 8 × 5 s", hold: 5, reps: 8, fast: 10, standing: false);
    public static readonly Exercise K4 = Kegel("Kegels: 10 × 5 s", hold: 5, reps: 10, fast: 10, standing: false);
    public static readonly Exercise K5 = Kegel("Kegels: 10 × 7 s", hold: 7, reps: 10, fast: 10, standing: false);
    public static readonly Exercise K6 = Kegel("Kegels: 10 × 10 s", hold: 10, reps: 10, fast: 10, standing: false);
    public static readonly Exercise K7 = Kegel("Standing kegels: 10 × 10 s", hold: 10, reps: 10, fast: 10, standing: true);

    static Exercise Kegel(string name, float hold, int reps, int fast, bool standing)
    {
        float slow = reps * (hold + Rest);
        int seconds = (int)MathF.Ceiling(slow + fast * Flick + 2);
        string text =
            $"{(standing ? "Stand" : "Sit")} tall. Squeeze and lift the muscles you'd use to hold in pee: hold {hold:0} s, " +
            $"relax fully 5 s, {reps} times; then {fast} quick squeezes. Breathe normally; keep buttocks, thighs and belly relaxed.";

        return Exercises.Side(name, text, Category.Core, (t, _) =>
        {
            // Squeeze strength 0..1: slow holds first, then the quick squeezes.
            float v;
            if (t < slow)
            {
                float ph = t % (hold + Rest);
                v = ph < 0.5f ? Exercises.Smooth(ph / 0.5f)
                  : ph < hold ? 1f
                  : ph < hold + 0.7f ? 1f - Exercises.Smooth((ph - hold) / 0.7f)
                  : 0f;
            }
            else
            {
                float ph = (t - slow) % Flick;
                v = (t - slow) < fast * Flick ? (ph < 0.35f ? Exercises.Smooth(ph / 0.35f) : 1f - Exercises.Smooth((ph - 0.35f) / 0.5f)) : 0f;
            }

            float breathe = 2 * Exercises.Wave(t, 5f);
            if (standing)
                return SidePose.Stand with { X = -6, Chest = breathe, Pulse = v };

            const float x = -10;
            var hip = new PointF(0, -58);
            var hand = SideFigure.Along(hip, 90, 44);
            return SidePose.Stand with
            {
                X = x, Torso = 180, Chest = breathe,
                NearThigh = 90, NearShin = 0, FarThigh = 88, FarShin = -2,
                NearHand = new PointF(x + hand.X, hand.Y - 6), FarHand = new PointF(x + hand.X - 3, hand.Y - 5), ElbowBend = 1,
                Prop = Prop.ChairUnderHip, Pulse = v,
            };
        }, seconds: seconds);
    }
}
