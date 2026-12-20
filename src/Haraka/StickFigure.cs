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
    static readonly Color Mint = Color.FromArgb(79, 209, 165), Night = Color.FromArgb(24, 27, 38);

    /// <summary>"Mint night": a mint disc, a dark crescent and a dark figure with arms raised inside it.
    /// Drawn on a 64-unit grid at any size; strokes get relatively thicker as the icon gets smaller so it still
    /// reads at 16 px in the tray.</summary>
    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size);
        float u = size / 64f;
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        RectangleF Circle(float cx, float cy, float r) => new((cx - r) * u, (cy - r) * u, 2 * r * u, 2 * r * u);

        using (var bg = new SolidBrush(Mint)) g.FillEllipse(bg, Circle(32, 32, 30));

        // Crescent: a circle with a slightly smaller, offset circle taken out (they meet at (40, 8) and (40, 56)).
        using (var outer = new GraphicsPath())
        using (var inner = new GraphicsPath())
        using (var crescent = new Region())
        using (var night = new SolidBrush(Night))
        {
            outer.AddEllipse(Circle(33, 32, 25));
            inner.AddEllipse(Circle(40, 32, 24));
            crescent.Intersect(outer);
            crescent.Exclude(inner);
            g.FillRegion(night, crescent);
        }

        // The figure, arms raised, standing in the crescent's opening.
        float w = size >= 64 ? 4.5f : size >= 48 ? 5.2f : size >= 32 ? 6f : size >= 24 ? 6.8f : 7.5f;
        using (var pen = new Pen(Night, w * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            void Line(float x1, float y1, float x2, float y2) => g.DrawLine(pen, x1 * u, y1 * u, x2 * u, y2 * u);
            Line(38, 27, 38, 42);                            // body
            Line(38, 42, 34, 52); Line(38, 42, 42, 52);      // legs
            Line(38, 30, 30.5f, 21); Line(38, 30, 45.5f, 21); // arms up, in a wide V clear of the head
        }
        using (var head = new SolidBrush(Night)) g.FillEllipse(head, Circle(38, 17.5f, 4f + w * 0.15f));
        return bmp;
    }

    /// <summary>Which tray icon: the app's own (workouts), water, prayer, or after work.</summary>
    public enum Kind { Workouts, Water, Prayer, Evening }

    static readonly Color Aqua = Color.FromArgb(94, 204, 245), Deep = Color.FromArgb(9, 37, 64), Gold = Color.FromArgb(233, 192, 96),
        Dusk = Color.FromArgb(255, 170, 110), DuskInk = Color.FromArgb(48, 41, 92);

    /// <summary>
    /// The tray icons, in the logo's style (a disc with one shape): workouts = the logo; water = an aqua disc with a
    /// deep-blue drop; prayer = a night disc with a gold crescent and star.
    /// </summary>
    public static Bitmap Render(int size, Kind kind)
    {
        if (kind == Kind.Workouts) return Render(size);
        var bmp = new Bitmap(size, size);
        float u = size / 64f;
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        RectangleF Circle(float cx, float cy, float r) => new((cx - r) * u, (cy - r) * u, 2 * r * u, 2 * r * u);
        if (kind == Kind.Water)
        {
            using (var bg = new SolidBrush(Aqua)) g.FillEllipse(bg, Circle(32, 32, 30));
            using var drop = new GraphicsPath();
            drop.AddArc(Circle(32, 39, 14), -30, 240);          // the round bottom
            drop.AddLine(19.9f * u, 32f * u, 32f * u, 9f * u);   // up to the tip…
            drop.CloseFigure();                                  // …and back down the other side
            using (var b = new SolidBrush(Deep)) g.FillPath(b, drop);
            if (size >= 24)
                using (var shine = new SolidBrush(Color.FromArgb(150, Aqua))) g.FillEllipse(shine, Circle(26.5f, 40, 3.5f));
        }
        else if (kind == Kind.Evening)
        {
            // A sunset disc with a dark check mark: the evening, planned.
            using (var bg = new SolidBrush(Dusk)) g.FillEllipse(bg, Circle(32, 32, 30));
            float w = size >= 32 ? 7f : 9f;
            using var pen = new Pen(DuskInk, w * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(19 * u, 33 * u), new PointF(28 * u, 42 * u), new PointF(46 * u, 22 * u) });
        }
        else
        {
            using (var bg = new SolidBrush(Night)) g.FillEllipse(bg, Circle(32, 32, 30));
            using var outer = new GraphicsPath();
            using var inner = new GraphicsPath();
            outer.AddEllipse(Circle(29, 33, 21));
            inner.AddEllipse(Circle(37, 28, 18));
            using var crescent = new Region(outer);
            crescent.Exclude(inner);
            using var gold = new SolidBrush(Gold);
            g.FillRegion(gold, crescent);
            // A small four-point star in the crescent's opening.
            float cx = 44 * u, cy = 34 * u, r = (size >= 24 ? 6.5f : 8f) * u, k = r * 0.32f;
            g.FillPolygon(gold, new[]
            {
                new PointF(cx, cy - r), new PointF(cx + k, cy - k), new PointF(cx + r, cy), new PointF(cx + k, cy + k),
                new PointF(cx, cy + r), new PointF(cx - k, cy + k), new PointF(cx - r, cy), new PointF(cx - k, cy - k),
            });
        }
        return bmp;
    }

    public static Icon Create(int size = 32, Kind kind = Kind.Workouts)
    {
        using var bmp = Render(size, kind);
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
