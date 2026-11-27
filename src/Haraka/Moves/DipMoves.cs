using System.Drawing.Drawing2D;

namespace Haraka;

/// <summary>Parallel-bar progressions (unlocked with Gear.DipBars).</summary>
public static class DipMoves
{
    // Hands on the bars (bar height about where the feet just reach the floor at the bottom of a dip).
    static readonly PointF Hand = new(14, -146);

    /// <summary>Upper body for dip depth v (0 = arms locked at the top, 1 = shoulders just below the elbows).</summary>
    static (PointF hip, float torso) Body(float v)
    {
        var shoulder = new PointF(Exercises.Lerp(Hand.X - 1, Hand.X + 22, v), Exercises.Lerp(Hand.Y - 83.95f, Hand.Y - 32, v));
        float torso = Exercises.Lerp(169, 148, v);   // slight forward lean that grows toward the bottom
        var d = SideFigure.Dir(torso);
        return (new PointF(shoulder.X - d.X * SideFigure.HipToShoulder, shoulder.Y - d.Y * SideFigure.HipToShoulder), torso);
    }

    static SidePose DipPose(float v, PointF hip, float torso) => new()
    {
        Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = Exercises.Lerp(0, 8, v),
        NearThigh = Exercises.Lerp(2, -12, v), NearShin = Exercises.Lerp(-70, -86, v),
        FarThigh = Exercises.Lerp(-2, -16, v), FarShin = Exercises.Lerp(-74, -90, v),
        NearHand = Hand, FarHand = new PointF(Hand.X - 3, Hand.Y), ElbowBend = -1,
        Prop = Prop.ParallelBars,
    };

    public static readonly Exercise SupportHold = new Exercise(
        "Support hold",
        "Grip the bars and press up until your arms are locked straight. Push the bars down so your shoulders drop away " +
        "from your ears, keep your body tall and still (knees slightly bent is fine) and breathe calmly.",
        Category.Strength, 45, false,
        (g, area, t, color) =>
        {
            float a = Exercises.Hold(t, 45);            // 0 = shoulders sunk, 1 = actively pushed down
            float lift = Exercises.Lerp(9, 0, a);
            var joint = new PointF(Hand.X - 1, Hand.Y - 83.95f);
            float torso = 169, chest = 1.5f * Exercises.Wave(t, 5f);
            var hip = HipFor(joint, lift, torso, chest);
            var p = new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Chest = chest,
                NearThigh = 4, NearShin = -22, NearFlex = -40, FarThigh = 0, FarShin = -26, FarFlex = -40,
            };
            DrawBars(g, area, Hand, color);
            DrawWithGirdle(g, area, p, lift, Hand, new PointF(Hand.X - 3, Hand.Y), -1, color);
        }) with { Needs = Gear.DipBars, Hold = true };

    public static readonly Exercise NegativeDips = Exercises.Side("Negative dips",
        "Jump or step up to the top support with arms locked. Lower yourself slowly, leaning slightly forward with elbows " +
        "going back, until your shoulders are just below your elbows. Put your feet down and get back to the top.",
        Category.Strength,
        (t, _) =>
        {
            const float P = 6.8f;
            float x = t % P;
            float v;
            if (x < 0.6f) v = 0;                                                                 // top
            else if (x < 4.6f) { float u = (x - 0.6f) / 4f; v = 0.5f * u + 0.5f * Exercises.Smooth(u); }   // slow 4 s lowering
            else if (x < 5.3f) v = 1;                                                            // feet find the floor
            else v = 1 - Exercises.Smooth((x - 5.3f) / 0.7f);                                    // hop back up

            var (hip, torso) = Body(v);
            var p = DipPose(v, hip, torso);

            // Feet: hang behind, reach down to the floor at the bottom, push off, tuck back up.
            float f = x < 4.6f ? 0
                    : x < 5.1f ? Exercises.Smooth((x - 4.6f) / 0.5f)
                    : x < 5.6f ? 1
                    : 1 - Exercises.Smooth((x - 5.6f) / 0.6f);
            if (f > 0)
            {
                var bottom = Body(1).hip;
                (float th, float sh, float flex) Leg(float thigh, float shin, float floorX)
                {
                    var hang = SideFigure.Along(SideFigure.Along(hip, thigh, SideFigure.Thigh), shin, SideFigure.Shin);
                    var a = new PointF(Exercises.Lerp(hang.X, floorX, f), Exercises.Lerp(hang.Y, -4, f));
                    var (th, sh) = SideFigure.Ik(hip, a, SideFigure.Thigh, SideFigure.Shin, 1);
                    return (th, sh, -sh * f);
                }
                var n = Leg(p.NearThigh, p.NearShin, bottom.X + 6);
                var fa = Leg(p.FarThigh, p.FarShin, bottom.X + 2);
                p = p with { NearThigh = n.th, NearShin = n.sh, NearFlex = n.flex, FarThigh = fa.th, FarShin = fa.sh, FarFlex = fa.flex };
            }
            return p;
        }, seconds: 45) with { Needs = Gear.DipBars };

    public static readonly Exercise Dips = Exercises.Side("Dips",
        "Start in a locked-arm support on the bars. Lean slightly forward and bend your elbows straight back to lower " +
        "until your shoulders are just below your elbows, then press back up to straight arms. Shoulders down, chest proud, no bouncing.",
        Category.Strength,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.6f, 0.2f, 1.1f, 0.5f);   // 1 = bottom
            var (hip, torso) = Body(v);
            return DipPose(v, hip, torso);
        }, seconds: 45) with { Needs = Gear.DipBars };

    // ---------- drawing helpers (support hold) ----------

    /// <summary>Hip position so that the shoulder joint (lift units above the spine's shoulder point) lands on `joint`.</summary>
    static PointF HipFor(PointF joint, float lift, float torso, float chest)
    {
        float c = torso + chest;
        var neck = SideFigure.Along(joint, c, -(lift - 4));
        var mid = SideFigure.Along(neck, c, -SideFigure.Spine);
        return SideFigure.Along(mid, torso, -SideFigure.Spine);
    }

    /// <summary>
    /// Draws a Fixed pose whose arms come from a shoulder joint `lift` units above the spine's shoulder point, so the
    /// shoulders can visibly sink toward the ears (lift &gt; 0) or push down (lift = 0) while the arms stay locked.
    /// </summary>
    static void DrawWithGirdle(Graphics g, RectangleF area, SidePose p, float lift, PointF nearHand, PointF farHand, int bend, Color color)
    {
        float c = p.Torso + p.Chest;
        var hip = new PointF(p.X, p.Y);
        var neck = SideFigure.Along(SideFigure.Along(hip, p.Torso, SideFigure.Spine), c, SideFigure.Spine);
        var joint = SideFigure.Along(neck, c, lift - 4);

        // The figure's own arms are folded flat along the upper spine (hidden under it); we draw the real ones.
        SideFigure.Draw(g, area, p with
        {
            NearHand = null, FarHand = null, ArmsRelative = false,
            NearArm = c - 180, NearFore = c, FarArm = c - 180, FarFore = c,
        }, color);

        float s = SideFigure.Scale(area);
        using var pen = new Pen(color, MathF.Max(1.6f, 7 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var farPen = new Pen(Color.FromArgb(120, color), pen.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        void Arm(Pen pn, PointF hand)
        {
            var (a1, a2) = SideFigure.Ik(joint, hand, SideFigure.Upper, SideFigure.Fore, bend);
            var e = SideFigure.Along(joint, a1, SideFigure.Upper);
            var h = SideFigure.Along(e, a2, SideFigure.Fore);
            g.DrawLines(pn, new[] { SideFigure.Project(area, joint), SideFigure.Project(area, e), SideFigure.Project(area, h) });
        }
        Arm(farPen, farHand);
        Arm(pen, nearHand);
    }

    /// <summary>The same bars Prop.ParallelBars draws, at a fixed hand point.</summary>
    static void DrawBars(Graphics g, RectangleF area, PointF h, Color color)
    {
        using var pp = new Pen(Color.FromArgb(85, color), MathF.Max(1.2f, 4 * SideFigure.Scale(area)))
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        PointF P(float x, float y) => SideFigure.Project(area, new PointF(x, y));
        float y = h.Y + 3;
        g.DrawLine(pp, P(h.X - 60, y), P(h.X + 60, y));
        g.DrawLine(pp, P(h.X - 50, y), P(h.X - 50, 0));
        g.DrawLine(pp, P(h.X + 50, y), P(h.X + 50, 0));
    }
}
