using System.Drawing.Drawing2D;
using static Haraka.Exercises;

namespace Haraka;

/// <summary>Rows for someone who has nothing but a sturdy door frame (Category.Strength).</summary>
public static class RowMoves
{
    public static readonly Exercise DoorFrameRows = Side("Door-frame rows",
        "Face the edge of a solid door frame with your toes near the threshold and grip it with both hands at chest height. " +
        "Lean back until your arms are straight and your body is one line, then pull your chest to the frame and lower slowly. " +
        "Test the frame first and use non-slip shoes or a non-slip floor.",
        Category.Strength,
        (t, _) => Row(ax: -14, lean0: 22, gripY: -175, v: Rep(t, 1.2f, 0.4f, 1.8f, 0.4f), oneArm: false)
                  with { Prop = Prop.DoorFrame },
        seconds: 45);

    public static readonly Exercise DeepDoorFrameRows = Side("Deep door-frame rows",
        "Same grip, but walk your feet forward past the frame so you lean back much further. Keep your body straight and " +
        "squeeze your shoulder blades as you pull your chest to the frame, then take a full three seconds to lower. " +
        "Only on a solid frame, with shoes or a floor that can't slip.",
        Category.Strength,
        (t, _) => Row(ax: 40, lean0: 44, gripY: -150, v: Rep(t, 1.3f, 0.4f, 3.0f, 0.4f), oneArm: false)
                  with { Prop = Prop.DoorFrame },
        seconds: 45);

    public static readonly Exercise OneArmDoorFrameRows = OneArm();

    // ---------- helpers ----------

    const float BodyToShoulder = SideFigure.Thigh + SideFigure.Shin + SideFigure.HipToShoulder;   // ankle → shoulder, body straight
    const float Reach = 83;                                                                          // arms (almost) straight

    static PointF Grip(float ax, float lean0, float gripY)
    {
        var s0 = SideFigure.Along(new PointF(ax, 0), 180 + lean0, BodyToShoulder);
        float dy = gripY - s0.Y;
        return new PointF(s0.X + MathF.Sqrt(Reach * Reach - dy * dy), gripY);
    }

    /// <summary>
    /// Straight body pivoting on the ankles (ax, 0). lean0 = backward lean (degrees) with straight arms. At the top the body
    /// has come forward until the hands are just in front of the chest (chest at the frame), but never past upright.
    /// v: 0 = arms straight, 1 = pulled in.
    /// </summary>
    static SidePose Row(float ax, float lean0, float gripY, float v, bool oneArm)
    {
        var ankle = new PointF(ax, 0);
        var grip = Grip(ax, lean0, gripY);
        // How far the hands are in front of the body line at a given lean (shrinks as the body comes forward).
        float InFront(float lean)
        {
            var n = SideFigure.Dir(90 + lean);
            return (grip.X - ankle.X) * n.X + (grip.Y - ankle.Y) * n.Y;
        }
        float lo = -20, hi = lean0;
        for (int i = 0; i < 30; i++)
        {
            float m = (lo + hi) / 2;
            if (InFront(m) > 10) hi = m; else lo = m;
        }
        float lean = Lerp(lean0, MathF.Max(2, hi), v);
        float torso = 180 + lean;
        var hip = SideFigure.Along(ankle, torso, SideFigure.Thigh + SideFigure.Shin);

        // Free hand (one-arm version) rests on the front of the hip.
        var onHip = SideFigure.Along(SideFigure.Along(hip, torso, 10), torso - 90, 13);
        return new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = 2 * v,
            NearThigh = lean, NearShin = lean, NearFlex = -lean,
            FarThigh = lean, FarShin = lean, FarFlex = -lean,   // far leg hidden behind the near one
            NearHand = grip, FarHand = oneArm ? onHip : new PointF(grip.X - 3, grip.Y + 2), ElbowBend = -1,
        };
    }

    static Exercise OneArm()
    {
        const int seconds = 60;
        const float half = seconds / 2f, ax = -6, lean0 = 18, gripY = -172;
        var grip = Grip(ax, lean0, gripY);
        return new Exercise("One-arm door-frame rows",
            "Grip a solid door frame at chest height with one hand, the other hand on your hip, and lean back with a straight " +
            "body. Pull your chest to the frame without twisting, hips square, then lower slowly. Non-slip footing only; " +
            "switch hands halfway.",
            Category.Strength, seconds, true, (g, area, t, col) =>
            {
                float tt = t % half;
                var p = Row(ax, lean0, gripY, Rep(tt, 1.3f, 0.4f, 2.0f, 0.4f), oneArm: true);
                if (t >= half) p = p.SwapSides();
                // Same door-frame post as Prop.DoorFrame, but pinned to the gripping hand on both sides.
                float s = SideFigure.Scale(area);
                using var pen = new Pen(Color.FromArgb(85, col), MathF.Max(1.2f, 4 * s))
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                PointF P(float x, float y) => SideFigure.Project(area, new PointF(x, y));
                float x = grip.X + 4;
                const float top = -282;
                g.DrawLine(pen, P(x, 0), P(x, top));
                g.DrawLine(pen, P(x + 12, 0), P(x + 12, top));
                g.DrawLine(pen, P(x - 4, top), P(x + 16, top));
                SideFigure.Draw(g, area, p, col);
            });
    }
}
