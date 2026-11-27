namespace Haraka;

/// <summary>Push-up progression: incline (hands on a desk) → knee → full → decline (feet on a chair).</summary>
public static class PushMoves
{
    /// <summary>
    /// One push-up pose. The body is a rigid line pivoting about the feet (or knees) while the hands stay planted.
    /// v: 0 = top (arms straight), 1 = bottom (chest near the hands).
    /// </summary>
    static SidePose Pose(float v, float pivotX, float pivotY, float lineLength, float handY, float bottomAboveHands, bool knees,
                         Prop prop = Prop.None)
    {
        const float arm = 83.5f;                                  // shoulder → hand with the arm straight (design units)
        float topY = handY - arm, bottomY = handY - bottomAboveHands;
        float Beta(float shoulderY) => MathF.Asin(Math.Clamp((pivotY - shoulderY) / lineLength, -0.95f, 0.95f)) * 180f / MathF.PI;
        float beta = Beta(Exercises.Lerp(topY, bottomY, v));
        float betaTop = Beta(topY);
        float hx = pivotX + lineLength * MathF.Cos(betaTop * MathF.PI / 180f);   // hands stay under the top-position shoulders

        var u = SideFigure.Dir(90 + beta);
        float toHip = lineLength - SideFigure.HipToShoulder;
        var hip = new PointF(pivotX + u.X * toHip, pivotY + u.Y * toHip);

        var p = new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = 90 + beta, Head = -8,
            NearThigh = beta - 90, FarThigh = beta - 90,
            NearHand = new PointF(hx, handY), FarHand = new PointF(hx - 3, handY), ElbowBend = -1,
            Prop = prop,
        };
        return knees
            ? p with { NearShin = -90, FarShin = -90, NearFlex = -90, FarFlex = -90 }
            : p with { NearShin = beta - 90, FarShin = beta - 90, NearFlex = 40 - beta, FarFlex = 40 - beta };
    }

    // Lower for ~1.8 s, a short pause, press up for ~1.1 s, a short rest.
    static float Rep(float t) => Exercises.Rep(t, 1.8f, 0.2f, 1.1f, 0.4f);

    public static readonly Exercise Incline = Exercises.Side("Incline push-ups",
        "Hands on a sturdy desk or counter (one that can't slide), a little wider than your shoulders, body in one straight line from " +
        "head to heels. Bend your elbows to bring your chest to the edge, then press back up. Keep your glutes squeezed and your hips level.",
        Category.Strength,
        (t, _) => Pose(Rep(t), -112, -8, 196, handY: -66, bottomAboveHands: 46, knees: false, Prop.DeskUnderHands),
        seconds: 45);

    public static readonly Exercise Knee = Exercises.Side("Knee push-ups",
        "Hands on the floor a little wider than your shoulders, knees down (on a mat or towel), and a straight line from your knees to " +
        "your head. Lower your chest to just above the floor, elbows about 45° from your body, then press up. Don't let your hips sag or pike.",
        Category.Strength,
        (t, _) => Pose(Rep(t), -75, -5, 138, handY: -3, bottomAboveHands: 20, knees: true),
        seconds: 45);

    public static readonly Exercise Full = Exercises.Side("Push-ups",
        "Hands on the floor a little wider than your shoulders, body in one straight line from head to heels. Lower your chest to just " +
        "above the floor, elbows about 45° from your body, then press back up. Glutes tight, belly braced, neck long.",
        Category.Strength,
        (t, _) => Pose(Rep(t), -112, -8, 196, handY: -3, bottomAboveHands: 20, knees: false),
        seconds: 45);

    public static readonly Exercise Decline = Exercises.Side("Decline push-ups",
        "Feet on a stable chair or step (never one on wheels), hands on the floor a little wider than your shoulders, body in one " +
        "straight line. Lower your chest to just above the floor, then press up. Keep your belly braced so your lower back doesn't sag.",
        Category.Strength,
        (t, _) => Pose(Rep(t), -112, -60, 196, handY: -3, bottomAboveHands: 20, knees: false, Prop.BenchUnderFeet),
        seconds: 45) with { Needs = Gear.Bench };
}
