using System.Drawing.Drawing2D;

namespace Haraka;

/// <summary>Pull-up bar progressions (unlocked with Gear.PullUpBar). Same bar placement as "Pull-ups".</summary>
public static class PullMoves
{
    static readonly PointF BarHand = new(8, -282);

    public static readonly Exercise ScapularPulls = new Exercise(
        "Scapular pulls",
        "Hang from the bar with straight arms and let your shoulders rise toward your ears. Without bending your elbows, " +
        "pull your shoulder blades down and back so your body lifts a few centimetres, pause, then lower back to the hang. " +
        "Small, slow and controlled; no swinging.",
        Category.Strength, 45, false,
        (g, area, t, color) =>
        {
            float v = Exercises.Rep(t, 1.0f, 1.0f, 1.3f, 0.7f);   // 0 = passive hang, 1 = shoulders pulled down
            var hand = BarHand;
            float dx = Exercises.Lerp(4, 9, v);
            var joint = new PointF(hand.X - dx, hand.Y + MathF.Sqrt(84 * 84 - dx * dx) - 0.05f);   // arms stay straight
            float torso = Exercises.Lerp(181, 183, v), chest = Exercises.Lerp(0, 7, v);
            float lift = Exercises.Lerp(15, 0, v);
            var hip = HipFor(joint, lift, torso, chest);
            var p = new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Chest = chest, Head = Exercises.Lerp(-24, -16, v),
                NearThigh = 24, NearShin = -74, FarThigh = 18, FarShin = -80,
            };
            DrawBar(g, area, hand, color);
            DrawWithGirdle(g, area, p, lift, hand, new PointF(hand.X - 3, hand.Y), 1, color);
        }) with { Needs = Gear.PullUpBar };

    public static readonly Exercise ArchHangs = new Exercise(
        "Arch hangs",
        "From a hang, pull your shoulders down and back, then lift your chest up toward the bar so your upper back arches " +
        "and your body tilts back slightly. Keep your elbows almost straight; the work comes from your back, not your arms. " +
        "Pause at the top, then lower back to the hang.",
        Category.Strength, 45, false,
        (g, area, t, color) =>
        {
            float v = Exercises.Rep(t, 1.4f, 1.6f, 1.4f, 0.6f);   // 0 = hang, 1 = arched
            var hand = BarHand;
            var hang = new PointF(hand.X - 4, hand.Y + MathF.Sqrt(84 * 84 - 16) - 0.05f);
            var arch = new PointF(hand.X - 28, hand.Y + 77);
            var joint = new PointF(Exercises.Lerp(hang.X, arch.X, v), Exercises.Lerp(hang.Y, arch.Y, v));
            float torso = Exercises.Lerp(181, 191, v), chest = Exercises.Lerp(0, 24, v);
            float lift = Exercises.Lerp(14, 0, Exercises.Smooth(v * 1.5f));   // shoulders set first, then the arch
            var hip = HipFor(joint, lift, torso, chest);
            var p = new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Chest = chest, Head = Exercises.Lerp(-24, -14, v),
                NearThigh = Exercises.Lerp(24, 30, v), NearShin = Exercises.Lerp(-74, -64, v),
                FarThigh = Exercises.Lerp(18, 24, v), FarShin = Exercises.Lerp(-80, -70, v),
            };
            DrawBar(g, area, hand, color);
            DrawWithGirdle(g, area, p, lift, hand, new PointF(hand.X - 3, hand.Y), 1, color);
        }) with { Needs = Gear.PullUpBar };

    // A sturdy box or chair behind the bar to step up from.
    const float BoxLeft = -90, BoxRight = -42, BoxTop = -78;

    public static readonly Exercise PullUpNegatives = new Exercise(
        "Pull-up negatives",
        "Step up from a sturdy box or chair so your chin is over the bar, then lift your feet. Lower yourself as slowly as " +
        "you can until your arms are straight, keeping your shoulders tight and legs still. Step back up and repeat.",
        Category.Strength, 45, false,
        (g, area, t, color) =>
        {
            const float P = 7.4f;
            float x = t % P;
            var hand = BarHand;
            var boxNear = new PointF(-58, BoxTop - 4);
            var boxFar = new PointF(-63, BoxTop - 4);

            // v: 1 = chin over the bar, 0 = dead hang.
            float v;
            if (x < 1.3f) v = 1;                                                     // on the box, then feet off
            else if (x < 5.3f) { float u = (x - 1.3f) / 4f; v = 1 - (0.5f * u + 0.5f * Exercises.Smooth(u)); }   // slow 4 s lowering
            else if (x < 6.3f) v = 0;                                                // hang, feet find the box
            else v = Exercises.Smooth((x - 6.3f) / 1.1f);                            // step up

            var shoulder = new PointF(hand.X - 6 - 6 * v, hand.Y + Exercises.Lerp(80, 20, v));
            const float torso = 182;
            var d = SideFigure.Dir(torso);
            var hip = new PointF(shoulder.X - d.X * SideFigure.HipToShoulder, shoulder.Y - d.Y * SideFigure.HipToShoulder);

            // Where each foot is: hanging (knees bent, feet back) or standing on the box.
            PointF HangAnkle(float th, float sh)
                => SideFigure.Along(SideFigure.Along(hip, th, SideFigure.Thigh), sh, SideFigure.Shin);
            (float th, float sh, float flex) Leg(PointF hang, PointF box, float delay)
            {
                PointF a; float onBox;
                if (x < 0.8f + delay) { a = box; onBox = 1; }
                else if (x < 1.3f + delay)
                {
                    float u = Exercises.Smooth((x - 0.8f - delay) / 0.5f);
                    a = new PointF(Exercises.Lerp(box.X, hang.X, u), Exercises.Lerp(box.Y, hang.Y, u) - 8 * MathF.Sin(MathF.PI * u));
                    onBox = 1 - u;
                }
                else if (x < 5.8f + delay) { a = hang; onBox = 0; }
                else if (x < 6.5f + delay)
                {
                    float u = Exercises.Smooth((x - 5.8f - delay) / 0.7f);
                    var c = new PointF(-10, -118);   // swing the foot up and over the box edge
                    float w = 1 - u;
                    a = new PointF(w * w * hang.X + 2 * w * u * c.X + u * u * box.X, w * w * hang.Y + 2 * w * u * c.Y + u * u * box.Y);
                    onBox = u;
                }
                else { a = box; onBox = 1; }
                var (th, sh) = SideFigure.Ik(hip, a, SideFigure.Thigh, SideFigure.Shin, 1);
                return (th, sh, Exercises.Lerp(0, -sh, onBox));
            }
            var near = Leg(HangAnkle(14, -40), boxNear, 0);
            var far = Leg(HangAnkle(8, -46), boxFar, 0.15f);

            DrawBox(g, area, color);
            SideFigure.Draw(g, area, new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = 6 * v,
                NearThigh = near.th, NearShin = near.sh, NearFlex = near.flex,
                FarThigh = far.th, FarShin = far.sh, FarFlex = far.flex,
                NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = 1,
                Prop = Prop.BarAtHands,
            }, color);
        }) with { Needs = Gear.PullUpBar };

    // ---------- drawing helpers ----------

    /// <summary>Hip position so that the shoulder joint (lift units above the spine's shoulder point) lands on `joint`.</summary>
    static PointF HipFor(PointF joint, float lift, float torso, float chest)
    {
        float c = torso + chest;
        var neck = SideFigure.Along(joint, c, -(lift - 4));
        var mid = SideFigure.Along(neck, c, -SideFigure.Spine);
        return SideFigure.Along(mid, torso, -SideFigure.Spine);
    }

    /// <summary>
    /// Draws a Fixed pose whose arms hang from a shoulder joint `lift` units above the spine's shoulder point, so the
    /// shoulder blades can visibly shrug (lift &gt; 0, shoulders by the ears) or pull down (lift = 0) with straight arms.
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

    static Pen PropPen(RectangleF area, Color color) =>
        new(Color.FromArgb(85, color), MathF.Max(1.2f, 4 * SideFigure.Scale(area)))
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    /// <summary>The same bar Prop.BarAtHands draws, at a fixed hand point.</summary>
    static void DrawBar(Graphics g, RectangleF area, PointF h, Color color)
    {
        using var pp = PropPen(area, color);
        PointF P(float x, float y) => SideFigure.Project(area, new PointF(x, y));
        g.DrawLine(pp, P(h.X - 70, h.Y), P(h.X + 70, h.Y));
        g.DrawLine(pp, P(h.X - 70, h.Y), P(h.X - 70, h.Y - 14));
        g.DrawLine(pp, P(h.X + 70, h.Y), P(h.X + 70, h.Y - 14));
    }

    static void DrawBox(Graphics g, RectangleF area, Color color)
    {
        using var pp = PropPen(area, color);
        PointF P(float x, float y) => SideFigure.Project(area, new PointF(x, y));
        g.DrawLines(pp, new[] { P(BoxLeft, 0), P(BoxLeft, BoxTop), P(BoxRight, BoxTop), P(BoxRight, 0) });
    }
}
