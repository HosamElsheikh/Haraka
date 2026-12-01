using static Haraka.Exercises;

namespace Haraka;

/// <summary>
/// Calves (Category.Calf): the two classic wall stretches, one for the upper calf (back knee straight) and one for the
/// lower calf (back knee bent), plus high knees for the morning wake-up break.
/// </summary>
public static class CalfMoves
{
    public static readonly Exercise WallCalfStretch = Side("Wall calf stretch",
        "Hands on a wall at shoulder height. Step one foot back, leg straight and heel pressed into the floor, toes pointing " +
        "forward. Bend the front knee and lean into the wall until you feel the back of the lower leg. Switch legs halfway.",
        Category.Calf,
        (t, d) => WallLean(Hold(t, d), bentBackKnee: false),
        seconds: 60, twoSided: true);

    public static readonly Exercise BentKneeCalfStretch = Side("Bent-knee calf stretch",
        "Same as the wall stretch, but step the back foot in a little and bend the back knee, heel still down. You'll feel it " +
        "lower, just above the heel: that's the deep calf muscle that cramps most. Switch legs halfway.",
        Category.Calf,
        (t, d) => WallLean(Hold(t, d), bentBackKnee: true),
        seconds: 60, twoSided: true);

    public static readonly Exercise HighKnees = Side("High knees",
        "Run in place, bringing your knees up toward hip height and pumping your arms. Stay light on the balls of your feet. " +
        "Lower-impact option: march fast with high knees instead.",
        Category.Warmup,
        (t, _) =>
        {
            // Seen side-on so the knee drive shows; arms pump opposite to the legs.
            float s = Sine(t, 0.6f), a = MathF.Max(0, s), b = MathF.Max(0, -s);
            return SidePose.Stand with
            {
                Torso = 176, Lift = 6 * MathF.Abs(s),
                NearThigh = 85 * a, NearShin = -8 * a, NearFlex = -20 * a,
                FarThigh = 85 * b, FarShin = -8 * b, FarFlex = -20 * b,
                NearArm = Lerp(-35, 45, b), NearFore = Lerp(-35, 45, b) + 85,
                FarArm = Lerp(-35, 45, a), FarFore = Lerp(-35, 45, a) + 85,
            };
        }, seconds: 30);

    /// <summary>
    /// Leaning into a wall (the door-frame edge at the hands), the far leg stretched back with its heel flat. v = 0..1 how
    /// far into the stretch. Both feet stay on the floor: the front thigh angle is solved to match the hip height.
    /// </summary>
    static SidePose WallLean(float v, bool bentBackKnee)
    {
        float backThigh, backShin;
        if (bentBackKnee) { backThigh = Lerp(-8, -4, v); backShin = Lerp(-22, -34, v); }
        else { backThigh = backShin = Lerp(-20, -30, v); }
        float height = SideFigure.Thigh * MathF.Cos(backThigh * MathF.PI / 180) + SideFigure.Shin * MathF.Cos(backShin * MathF.PI / 180);
        const float frontShin = -2;
        float cosFront = Math.Clamp((height - SideFigure.Shin * MathF.Cos(frontShin * MathF.PI / 180)) / SideFigure.Thigh, -1, 1);
        float frontThigh = MathF.Acos(cosFront) * 180 / MathF.PI;

        const float x = -20;
        float torso = bentBackKnee ? Lerp(176, 166, v) : 180 + backShin;   // straight knee: body in one line with the back leg
        var hip = new PointF(x, -height);
        var shoulder = SideFigure.Along(hip, torso, SideFigure.HipToShoulder);
        var hand = new PointF(shoulder.X + 66, shoulder.Y - 6);
        return SidePose.Stand with
        {
            X = x, Torso = torso,
            NearThigh = frontThigh, NearShin = frontShin, NearFlex = 2,
            FarThigh = backThigh, FarShin = backShin, FarFlex = -backShin,
            NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y + 2), ElbowBend = -1,
            Prop = Prop.DoorFrame,
        };
    }
}
