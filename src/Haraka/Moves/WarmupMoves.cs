using System.Drawing.Drawing2D;
using System.Numerics;
using static Haraka.Exercises;

namespace Haraka;

/// <summary>Warm-up drills from the Recommended Routine: wrist prep, arm circles and the shoulder band warm-up.</summary>
public static class WarmupMoves
{
    public static readonly Exercise GmbWristPrep = new(
        "GMB wrist prep",
        "Get on hands and knees, hands flat under your shoulders with the fingers pointing forward, and slowly rock your " +
        "weight forward over your hands and back. Then turn your hands so the fingers point toward your knees and gently " +
        "sit back. Keep your palms flat and only go as far as feels comfortable.",
        Category.Warmup, 30, false, DrawWristPrep);

    public static readonly Exercise ArmCircles = new(
        "Arm circles",
        "Stand tall with your arms straight and draw big, slow circles, brushing past your ears at the top. " +
        "Halfway through, reverse the direction. Keep your ribs down and your shoulders away from your ears.",
        Category.Warmup, 30, false, DrawArmCircles);

    public static readonly Exercise ShoulderBandWarmup = new Exercise(
        "Shoulder band warm-up",
        "Hold a light band with straight arms and pull it apart until it touches your chest. Next, with a wide grip, " +
        "pass it over your head and behind you and back; then, with the band overhead, pull it down behind your head into a W. " +
        "Move slowly, and widen your grip if anything pinches.",
        Category.Warmup, 45, false, DrawBandWarmup) with { Needs = Gear.Band };

    // ===================== GMB wrist prep (side view) =====================

    static void DrawWristPrep(Graphics g, RectangleF area, float t, Color color)
    {
        // 0-15 s: fingers forward, rock forward over the hands and back.  15-30 s: fingers toward the knees, sit back.
        bool fingersBack = t >= 15;
        float lt = fingersBack ? t - 15 : t;
        float rock = fingersBack
            ? -Rep(lt, 1.6f, 1.2f, 1.6f, 0.6f)                  // 0 → -1 (hips back toward the heels) → 0
            : Rock(lt, 4.2f);                                    // 0 → +1 (forward) → 0 → -1 (back) → 0

        const float kneeX = -45, handX = kneeX + 79;
        float thigh = rock >= 0 ? -30 * rock : -38 * rock;      // hip ahead of / behind the knee
        var knee = new PointF(kneeX, 0);
        var hip = new PointF(knee.X - SideFigure.Thigh * SideFigure.Dir(thigh).X, knee.Y - SideFigure.Thigh * SideFigure.Dir(thigh).Y);
        var hand = new PointF(handX, 0);
        var shoulder = Upper(hip, SideFigure.HipToShoulder, hand, 83.8f);
        float torso = SideFigure.AngleOf(shoulder.X - hip.X, shoulder.Y - hip.Y);

        var p = new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = 4,
            NearThigh = thigh, NearShin = -90, NearFlex = -90,
            FarThigh = thigh - 2, FarShin = -90, FarFlex = -90,
            NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = -1,
        };
        SideFigure.Draw(g, area, p, color);

        // Flat hands on the floor: the fingers show which way the hands point.
        float s = SideFigure.Scale(area), dir = fingersBack ? -1 : 1;
        using var far = new Pen(Color.FromArgb(120, color), MathF.Max(1.6f, 6 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var near = new Pen(color, MathF.Max(1.6f, 6 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(far, SideFigure.Project(area, new(hand.X - 3, -2)), SideFigure.Project(area, new(hand.X - 3 + dir * 15, -2)));
        g.DrawLine(near, SideFigure.Project(area, new(hand.X, -2)), SideFigure.Project(area, new(hand.X + dir * 15, -2)));
    }

    /// <summary>Slow rock: forward, back through the middle, backward, return. Pauses briefly at each end.</summary>
    static float Rock(float t, float period)
    {
        float x = t % period / period;   // 0..1
        float a = Smooth(Math.Clamp((x - 0.00f) / 0.22f, 0, 1)) - Smooth(Math.Clamp((x - 0.30f) / 0.22f, 0, 1));
        float b = Smooth(Math.Clamp((x - 0.52f) / 0.20f, 0, 1)) - Smooth(Math.Clamp((x - 0.78f) / 0.20f, 0, 1));
        return a - 0.6f * b;
    }

    /// <summary>Upper intersection of the circle (c1, r1) and the circle (c2, r2): a joint reaching both.</summary>
    static PointF Upper(PointF c1, float r1, PointF c2, float r2)
    {
        float dx = c2.X - c1.X, dy = c2.Y - c1.Y, d = MathF.Sqrt(dx * dx + dy * dy);
        d = Math.Clamp(d, MathF.Abs(r1 - r2) + 0.01f, r1 + r2 - 0.01f);
        float a = (r1 * r1 - r2 * r2 + d * d) / (2 * d), h = MathF.Sqrt(MathF.Max(0, r1 * r1 - a * a));
        float ux = dx / d, uy = dy / d;
        var m = new PointF(c1.X + ux * a, c1.Y + uy * a);
        var p1 = new PointF(m.X - uy * h, m.Y + ux * h);
        var p2 = new PointF(m.X + uy * h, m.Y - ux * h);
        return p1.Y < p2.Y ? p1 : p2;
    }

    // ===================== Arm circles (front view) =====================

    // Hand direction for a big arm circle: a cone around an axis pointing out and forward (the scapular plane).
    // theta = 0 hand low, 90 in front, 180 overhead, 270 out to the side / behind. Increasing theta = forward circles.
    static Vector3 Circle(float theta)
    {
        const float cosPhi = 0.57f, sinPhi = 0.82f, ax = 0.8f, az = 0.6f;
        float r = theta * MathF.PI / 180f, sn = MathF.Sin(r), cs = MathF.Cos(r);
        return new Vector3(cosPhi * ax - sinPhi * sn * az, -sinPhi * cs, cosPhi * az + sinPhi * sn * ax);
    }

    static float CircleAngle(float t)
    {
        const float P = 3f;                         // one slow circle every 3 s
        float ease = Smooth(t / 1.2f);              // start from the arms hanging
        if (t < 15) return 360 * t / P - 20 * (1 - ease);
        return -360 * (t - 15) / P;                 // second half: backward circles
    }

    static void DrawArmCircles(Graphics g, RectangleF area, float t, Color color)
    {
        float th = CircleAngle(t);
        var d = Circle(th);
        var arm = new ArmPair(d, d, d, d);
        // A fading trail behind each hand shows the direction of the circle.
        var trail = new List<Vector3>();
        float dirSign = t < 15 ? 1 : -1;
        for (int i = 0; i <= 14; i++) trail.Add(Circle(th - dirSign * i * 9));
        DrawFront(g, area, color, arm, band: false, trail: trail);
    }

    // ===================== Shoulder band warm-up (front view) =====================

    static ArmPair BandDrill(int drill, float lt)
    {
        switch (drill)
        {
            case 0:   // band pull-aparts: straight arms at chest height, from hands together to arms wide
            {
                float v = Rep(lt, 1.0f, 0.6f, 1.2f, 0.4f);
                float psi = Lerp(0, 84, v) * MathF.PI / 180f;
                var dir = Vector3.Normalize(new Vector3(MathF.Sin(psi), -0.2f, MathF.Cos(psi)));
                return new ArmPair(dir, dir, dir, dir);
            }
            case 1:   // pass-throughs ("dislocates"): wide grip, straight arms from the front, over the head, behind
            {
                float v = Rep(lt, 1.8f, 0.3f, 1.8f, 0.3f);
                float th = Lerp(14, 346, v) * MathF.PI / 180f;
                var dir = new Vector3(0.5f, -0.866f * MathF.Cos(th), 0.866f * MathF.Sin(th));
                return new ArmPair(dir, dir, dir, dir);
            }
            default:  // overhead pull-downs: band overhead, pull it apart down behind the head into a W
            {
                float v = Rep(lt, 1.3f, 0.6f, 1.3f, 0.4f);
                float a = Lerp(166, 62, v) * MathF.PI / 180f;
                var up = Vector3.Normalize(new Vector3(MathF.Sin(a), -MathF.Cos(a), -0.18f * v));
                var fore = Vector3.Normalize(new Vector3(0.30f, 0.95f, -0.15f));
                return new ArmPair(up, Vector3.Normalize(Vector3.Lerp(up, fore, Smooth(v * 1.4f))),
                                   up, Vector3.Normalize(Vector3.Lerp(up, fore, Smooth(v * 1.4f))));
            }
        }
    }

    static void DrawBandWarmup(Graphics g, RectangleF area, float t, Color color)
    {
        const float Block = 15, Blend = 1.0f;
        int drill = Math.Min(2, (int)(t / Block));
        float lt = t - drill * Block;
        var arms = BandDrill(drill, lt);
        if (drill > 0 && lt < Blend)
        {
            // Ease from the last drill's position into the next one.
            var prev = BandDrill(drill - 1, Block);
            arms = ArmPair.Mix(prev, arms, Smooth(lt / Blend));
        }
        DrawFront(g, area, color, arms, band: true);
    }

    // ===================== front-view figure with 3-D arms =====================

    /// <summary>
    /// Upper-arm and forearm directions for each arm, as unit vectors: X = out to that arm's side, Y = up, Z = toward the
    /// viewer. Drawing just drops Z, so an arm pointing forward is foreshortened the way it looks from the front.
    /// </summary>
    readonly record struct ArmPair(Vector3 LUpper, Vector3 LFore, Vector3 RUpper, Vector3 RFore)
    {
        public static ArmPair Mix(ArmPair a, ArmPair b, float v) => new(
            N(Vector3.Lerp(a.LUpper, b.LUpper, v)), N(Vector3.Lerp(a.LFore, b.LFore, v)),
            N(Vector3.Lerp(a.RUpper, b.RUpper, v)), N(Vector3.Lerp(a.RFore, b.RFore, v)));
        static Vector3 N(Vector3 x) => x.LengthSquared() < 1e-6f ? new Vector3(0, -1, 0) : Vector3.Normalize(x);
    }

    // Same proportions as StickFigure (standing pose), so it matches the other front-view exercises.
    const float Thigh = 58, Shin = 58, TorsoLen = 84, UpperLen = 44, ForeLen = 40;
    const float HeadR = 17, Neck = 7, HipHalf = 10, ShoulderHalf = 20, FootLen = 13, DesignHeight = 320;

    static void DrawFront(Graphics g, RectangleF area, Color color, ArmPair arms, bool band, List<Vector3>? trail = null)
    {
        float s = area.Height / DesignHeight;
        float cx = area.Left + area.Width / 2, groundY = area.Bottom - 12 * s;

        using var pen = new Pen(color, MathF.Max(1.6f, 7 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(color);
        using (var shadow = new SolidBrush(Color.FromArgb(35, color)))
            g.FillEllipse(shadow, cx - 70 * s, groundY - 6 * s, 140 * s, 12 * s);

        // Legs: standing, feet a little apart (StickFigure's Pose.Standing).
        float h = 6 * MathF.PI / 180f;
        var kneeOff = new PointF(MathF.Sin(h) * Thigh, MathF.Cos(h) * Thigh);
        float footY = kneeOff.Y + Shin;
        float hipY = groundY - footY * s;
        var hip = new PointF(cx, hipY);
        foreach (int side in new[] { -1, 1 })
        {
            var hp = new PointF(cx + side * HipHalf * s, hipY);
            var k = new PointF(hp.X + side * kneeOff.X * s, hp.Y + kneeOff.Y * s);
            var an = new PointF(k.X, hp.Y + footY * s);
            g.DrawLines(pen, new[] { hp, k, an, new PointF(an.X + side * FootLen * s, an.Y) });
        }
        g.DrawLine(pen, cx - HipHalf * s, hipY, cx + HipHalf * s, hipY);

        var neck = new PointF(cx, hipY - TorsoLen * s);
        var lSh = new PointF(cx - ShoulderHalf * s, neck.Y + 4 * s);
        var rSh = new PointF(cx + ShoulderHalf * s, neck.Y + 4 * s);

        PointF[] Arm(PointF sh, int side, Vector3 up, Vector3 fore)
        {
            var e = new PointF(sh.X + side * up.X * UpperLen * s, sh.Y - up.Y * UpperLen * s);
            return new[] { sh, e, new PointF(e.X + side * fore.X * ForeLen * s, e.Y - fore.Y * ForeLen * s) };
        }
        var la = Arm(lSh, -1, arms.LUpper, arms.LFore);
        var ra = Arm(rSh, 1, arms.RUpper, arms.RFore);
        float handZ = (arms.LUpper.Z * UpperLen + arms.LFore.Z * ForeLen + arms.RUpper.Z * UpperLen + arms.RFore.Z * ForeLen) / 2;
        bool behind = handZ < -8, armsBehind = handZ < -40;

        var bandColor = Color.FromArgb(behind ? 120 : 220, 240, 170, 90);
        using var bandPen = new Pen(bandColor, MathF.Max(1.2f, 3.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var dimPen = new Pen(Color.FromArgb(150, color), pen.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        if (trail is not null)
        {
            // Fading dots along the path the hands just travelled.
            for (int i = 1; i < trail.Count; i++)
            {
                int alpha = (int)(110 * (1 - i / (float)trail.Count));
                using var dot = new SolidBrush(Color.FromArgb(alpha, color));
                float r = (3.2f - 1.6f * i / trail.Count) * s * 1.4f;
                foreach (var (sh, side) in new[] { (lSh, -1), (rSh, 1) })
                {
                    var q = new PointF(sh.X + side * trail[i].X * (UpperLen + ForeLen) * s, sh.Y - trail[i].Y * (UpperLen + ForeLen) * s);
                    g.FillEllipse(dot, q.X - r, q.Y - r, 2 * r, 2 * r);
                }
            }
        }

        // Anything behind the body is drawn first (and dimmer) so the torso passes in front of it.
        if (band && behind) g.DrawLine(bandPen, la[2], ra[2]);
        if (armsBehind) { g.DrawLines(dimPen, la); g.DrawLines(dimPen, ra); }

        g.DrawLine(pen, hip, neck);
        g.DrawLine(pen, lSh, rSh);
        var headBase = new PointF(cx, neck.Y - Neck * s);
        var headC = new PointF(cx, neck.Y - (Neck + HeadR) * s);
        g.DrawLine(pen, neck, headBase);
        g.FillEllipse(fill, headC.X - HeadR * s, headC.Y - HeadR * s, 2 * HeadR * s, 2 * HeadR * s);

        if (band && !behind) g.DrawLine(bandPen, la[2], ra[2]);
        if (!armsBehind) { g.DrawLines(pen, la); g.DrawLines(pen, ra); }

        // A hand coming toward the viewer: a fist seen end-on, bigger the more the arm points at you.
        foreach (var (pts, up, fore) in new[] { (la, arms.LUpper, arms.LFore), (ra, arms.RUpper, arms.RFore) })
        {
            float z = (up.Z * UpperLen + fore.Z * ForeLen) / (UpperLen + ForeLen);
            if (z < 0.35f) continue;
            float r = (4 + 5 * (z - 0.35f)) * s;
            g.FillEllipse(fill, pts[2].X - r, pts[2].Y - r, 2 * r, 2 * r);
        }
    }
}
