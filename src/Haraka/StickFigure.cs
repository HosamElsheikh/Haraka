using System.Drawing.Drawing2D;

namespace Haraka;

public static class StickFigure
{
    // Body proportions in "design units"; the figure is scaled to fit the target rectangle.
    const float Thigh = 58, Shin = 58, Torso = 84, Upper = 44, Fore = 40;
    const float HeadR = 17, Neck = 7, HipHalf = 10, ShoulderHalf = 20, FootLen = 13;
    const float DesignHeight = 320;

    static float Rad(float deg) => deg * MathF.PI / 180f;

    public static void Draw(Graphics g, RectangleF area, Pose p, Color color, bool showGround = true)
    {
        float s = area.Height / DesignHeight;
        float cx = area.Left + area.Width / 2;
        float groundY = area.Bottom - 12 * s;

        using var pen = new Pen(color, MathF.Max(1.6f, 7 * s))
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(color);

        if (showGround)
        {
            using var shadow = new SolidBrush(Color.FromArgb(35, color));
            g.FillEllipse(shadow, cx - 70 * s, groundY - 6 * s, 140 * s, 12 * s);
        }

        // Legs (positions relative to each hip, in design units). Hip height comes from the standing leg,
        // so squats lower the body and knee raises lift the other foot automatically.
        var (lKnee, lFoot, lExt) = Leg(p.LHip, p.LKnee, p.LLift, -1);
        var (rKnee, rFoot, rExt) = Leg(p.RHip, p.RKnee, p.RLift, +1);
        float maxExt = MathF.Max(lExt, rExt);
        float hipY = groundY - p.Heel * s - maxExt * s;
        var hip = new PointF(cx, hipY);
        var lHip = new PointF(cx - HipHalf * s, hipY);
        var rHip = new PointF(cx + HipHalf * s, hipY);

        void DrawLeg(PointF hipPt, PointF knee, PointF foot, float ext, int side)
        {
            var k = new PointF(hipPt.X + knee.X * s, hipPt.Y + knee.Y * s);
            var ankle = new PointF(hipPt.X + foot.X * s, hipPt.Y + foot.Y * s);
            bool planted = ext >= maxExt - 0.5f;
            var toe = new PointF(ankle.X + side * FootLen * s, ankle.Y + (planted ? p.Heel * s : 0));
            g.DrawLines(pen, new[] { hipPt, k, ankle, toe });
        }
        DrawLeg(lHip, lKnee, lFoot, lExt, -1);
        DrawLeg(rHip, rKnee, rFoot, rExt, +1);
        g.DrawLine(pen, lHip, rHip);

        // Upper body: everything above the hips rotates with the lean.
        float lean = Rad(p.Lean), cos = MathF.Cos(lean), sin = MathF.Sin(lean);
        PointF At(PointF origin, float x, float y) =>
            new(origin.X + (x * cos - y * sin) * s, origin.Y + (x * sin + y * cos) * s);

        var neck = At(hip, 0, -Torso);
        var lSh = At(neck, -ShoulderHalf, 4 - p.Shrug);
        var rSh = At(neck, ShoulderHalf, 4 - p.Shrug);
        g.DrawLine(pen, hip, neck);
        g.DrawLine(pen, lSh, rSh);

        PointF Arm(PointF sh, float shoulderDeg, float elbowDeg, int side)
        {
            float a = Rad(shoulderDeg), f = Rad(shoulderDeg + elbowDeg);
            var elbow = At(sh, side * MathF.Sin(a) * Upper, MathF.Cos(a) * Upper);
            var hand = At(elbow, side * MathF.Sin(f) * Fore, MathF.Cos(f) * Fore);
            g.DrawLines(pen, new[] { sh, elbow, hand });
            return hand;
        }
        var lHand = Arm(lSh, p.LShoulder, p.LElbow, -1);
        var rHand = Arm(rSh, p.RShoulder, p.RElbow, +1);

        if (p.Band)
        {
            // Resistance band held between the hands: thinner, warm-coloured, so it reads as elastic.
            using var band = new Pen(Color.FromArgb(220, 240, 170, 90), MathF.Max(1.2f, 3.2f * s))
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(band, lHand, rHand);
        }

        float tilt = Rad(p.HeadTilt);
        var headBase = At(neck, MathF.Sin(tilt) * Neck, -MathF.Cos(tilt) * Neck);
        var headC = At(neck, MathF.Sin(tilt) * (Neck + HeadR), -MathF.Cos(tilt) * (Neck + HeadR));
        g.DrawLine(pen, neck, headBase);
        float r = HeadR * s;
        g.FillEllipse(fill, headC.X - r, headC.Y - r, 2 * r, 2 * r);
    }

    static (PointF knee, PointF foot, float extent) Leg(float hipDeg, float kneeDeg, float lift, int side)
    {
        float h = Rad(hipDeg), shinA = Rad(hipDeg - kneeDeg);
        float thigh = Thigh * (1 - 0.7f * Math.Clamp(lift, 0f, 1f)); // knee coming toward the viewer = foreshortened thigh
        var knee = new PointF(side * MathF.Sin(h) * thigh, MathF.Cos(h) * thigh);
        var foot = new PointF(knee.X + side * MathF.Sin(shinA) * Shin, knee.Y + MathF.Cos(shinA) * Shin);
        return (knee, foot, foot.Y);
    }
}

public static class AppIcon
{
    /// <summary>Green disc with a dark figure, arms up. Drawn at any size.</summary>
    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size);
        float u = size / 32f;
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var bg = new SolidBrush(Color.FromArgb(79, 209, 165));
        g.FillEllipse(bg, 1 * u, 1 * u, 30 * u, 30 * u);
        var pose = Pose.Standing with { LShoulder = 140, RShoulder = 140, LHip = 14, RHip = 14, LKnee = 14, RKnee = 14 };
        StickFigure.Draw(g, new RectangleF(4 * u, 3 * u, 24 * u, 27 * u), pose, Color.FromArgb(24, 27, 38), showGround: false);
        return bmp;
    }

    public static Icon Create(int size = 32)
    {
        using var bmp = Render(size);
        return Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>One shared 32 px icon for windows (each Create() makes a new native icon handle).</summary>
    public static Icon Shared => _shared ??= Create(32);
    static Icon? _shared;

    /// <summary>Writes a multi-size .ico (PNG entries) — used once to make app.ico for the exe/taskbar.</summary>
    public static void SaveIco(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = sizes.Select(s =>
        {
            using var b = Render(s);
            using var ms = new MemoryStream();
            b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return ms.ToArray();
        }).ToArray();

        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);   // ICONDIR
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)                                 // ICONDIRENTRY
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
    }
}
