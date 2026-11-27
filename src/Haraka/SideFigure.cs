using System.Drawing.Drawing2D;

namespace Haraka;

/// <summary>
/// Furniture/equipment drawn with the side-view figure. It attaches to the body so it always lines up.
/// Flags: combine them (e.g. FootAnchor | BandToAnchor for banded Nordic curls).
/// </summary>
[Flags]
public enum Prop
{
    None = 0,
    ChairAtHands = 1 << 0,    // chair seat under the hands, behind the body (dips)
    TableAboveHands = 1 << 1, // table edge in the hands, body underneath (inverted rows)
    ChairUnderHip = 1 << 2,   // sitting on a chair
    ChairUnderFoot = 1 << 3,  // foot resting on a chair seat / bench / step (whichever foot is higher)
    BarAtHands = 1 << 4,      // pull-up bar in the hands
    StrapToFoot = 1 << 5,     // towel/strap from the hands to the raised foot
    DoorFrame = 1 << 6,       // door-frame edge (seen side-on) at the near hand, floor to lintel
    ParallelBars = 1 << 7,    // dip bars / parallettes under the hands
    BandToAnchor = 1 << 8,    // resistance band from the near hand to SidePose.Anchor
    AbWheel = 1 << 9,         // ab wheel under the hands, on the floor
    FootAnchor = 1 << 10,     // padded anchor over the heels (couch edge, partner's hands) for Nordic curls
    TableUnderHips = 1 << 11, // table / bench top under the torso, hips at its edge (reverse hyperextension)
    DeskUnderHands = 1 << 12, // desk / counter under the hands, extending forward (incline push-ups)
    BenchUnderFeet = 1 << 13, // chair / bench seat under the feet, behind the body (decline push-ups)
}

/// <summary>
/// Side-view pose, figure facing right. All angles are degrees measured from "pointing straight down",
/// increasing toward the front: 0 = down, 90 = forward (right), 180 = up, -90 = backward (left).
/// Limb angles are absolute (not relative to the parent bone) unless noted.
/// Coordinates are design units with the ground at y = 0 and up being negative.
/// </summary>
public struct SidePose
{
    public float Torso;      // lower spine (hip → mid-back). Standing = 180
    public float Chest;      // upper spine, relative to the lower spine (+ rotates toward 180 when facing right)
    public float Head;       // relative to the upper spine
    public float NearThigh, NearShin, FarThigh, FarShin;
    public float NearFlex, FarFlex;   // ankle: + = toes pulled up
    public float NearArm, NearFore, FarArm, FarFore;
    public bool ArmsRelative;         // arm angles follow the chest (180 = chest direction) instead of being absolute
    public PointF? NearHand, FarHand; // world targets; when set, the arm is solved with IK
    public int ElbowBend;             // which way the IK elbow bends: +1 or -1 (0 = +1)
    public bool Fixed;                // true: hip sits at (X, Y). false: lowest body point rests on the ground at hip x = X
    public float X, Y;
    public float Lift;                // extra height above the ground when not Fixed (body thickness when lying down)
    public Prop Prop;
    public PointF? Anchor;            // world point the band is tied to (Prop.BandToAnchor)
    public float Pulse;               // 0..1 glowing ring at the pelvis (kegels)

    public static SidePose Stand => new()
    {
        Torso = 180,
        NearArm = 6, NearFore = 14, FarArm = -6, FarFore = 4,
        FarThigh = -3, FarShin = -3,
    };

    /// <summary>Near and far limbs trade places (do the other side).</summary>
    public SidePose SwapSides() => this with
    {
        NearThigh = FarThigh, FarThigh = NearThigh,
        NearShin = FarShin, FarShin = NearShin,
        NearFlex = FarFlex, FarFlex = NearFlex,
        NearArm = FarArm, FarArm = NearArm,
        NearFore = FarFore, FarFore = NearFore,
        NearHand = FarHand, FarHand = NearHand,
    };
}

public static class SideFigure
{
    public const float Thigh = 58, Shin = 58, Spine = 42, Upper = 44, Fore = 40;
    public const float HeadR = 17, Neck = 7, FootLen = 13, DesignHeight = 320;
    /// <summary>Hip to shoulder distance along a straight spine.</summary>
    public const float HipToShoulder = 2 * Spine - 4;

    public static PointF Dir(float deg)
    {
        float r = deg * MathF.PI / 180f;
        return new PointF(MathF.Sin(r), MathF.Cos(r));
    }

    public static float AngleOf(float dx, float dy) => MathF.Atan2(dx, dy) * 180f / MathF.PI;

    public static PointF Along(PointF p, float deg, float len)
    {
        var d = Dir(deg);
        return new PointF(p.X + d.X * len, p.Y + d.Y * len);
    }

    /// <summary>Two-bone IK: angles of the first and second bone so the chain reaches from → to.</summary>
    public static (float a1, float a2) Ik(PointF from, PointF to, float l1, float l2, int bend)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        float baseA = AngleOf(dx, dy);
        float d = Math.Clamp(dist, MathF.Abs(l1 - l2) + 0.01f, l1 + l2 - 0.01f);
        float cos = (l1 * l1 + d * d - l2 * l2) / (2 * l1 * d);
        float alpha = MathF.Acos(Math.Clamp(cos, -1f, 1f)) * 180f / MathF.PI;
        float a1 = baseA + (bend < 0 ? -alpha : alpha);
        var mid = Along(from, a1, l1);
        return (a1, AngleOf(to.X - mid.X, to.Y - mid.Y));
    }

    public static void Draw(Graphics g, RectangleF area, SidePose p, Color color)
    {
        float s = area.Height / DesignHeight;
        float cx = area.Left + area.Width / 2, groundY = area.Bottom - 12 * s;

        // ---- body relative to the hip ----
        var hip = PointF.Empty;
        var mid = Along(hip, p.Torso, Spine);
        float chest = p.Torso + p.Chest;
        var neck = Along(mid, chest, Spine);
        var shoulder = Along(neck, chest, -4);
        float headA = chest + p.Head;
        var headBase = Along(neck, headA, Neck);
        var headC = Along(neck, headA, Neck + HeadR);

        (PointF knee, PointF ankle, PointF toe) Leg(float th, float sh, float flex)
        {
            var k = Along(hip, th, Thigh);
            var a = Along(k, sh, Shin);
            return (k, a, Along(a, sh + 90 + flex, FootLen));
        }
        var nl = Leg(p.NearThigh, p.NearShin, p.NearFlex);
        var fl = Leg(p.FarThigh, p.FarShin, p.FarFlex);

        float armOff = p.ArmsRelative ? chest - 180 : 0;
        PointF[] ArmFk(float up, float fore)
        {
            var e = Along(shoulder, up + armOff, Upper);
            return new[] { shoulder, e, Along(e, fore + armOff, Fore) };
        }
        var na = ArmFk(p.NearArm, p.NearFore);
        var fa = ArmFk(p.FarArm, p.FarFore);

        // ---- place in the world ----
        PointF off;
        if (p.Fixed) off = new PointF(p.X, p.Y);
        else
        {
            var pts = new List<PointF> { hip, mid, neck, nl.knee, nl.ankle, nl.toe, fl.knee, fl.ankle, fl.toe };
            if (p.NearHand is null) pts.AddRange(na);
            if (p.FarHand is null) pts.AddRange(fa);
            off = new PointF(p.X, -pts.Max(q => q.Y) - p.Lift);
        }
        PointF W(PointF q) => new(q.X + off.X, q.Y + off.Y);

        int bend = p.ElbowBend < 0 ? -1 : 1;
        PointF[] ArmWorld(PointF[] fk, PointF? target)
        {
            if (target is not PointF t) return fk.Select(W).ToArray();
            var sh = W(shoulder);
            var (a1, a2) = Ik(sh, t, Upper, Fore, bend);
            var e = Along(sh, a1, Upper);
            return new[] { sh, e, Along(e, a2, Fore) };
        }
        var nearArm = ArmWorld(na, p.NearHand);
        var farArm = ArmWorld(fa, p.FarHand);

        PointF S(PointF w) => new(cx + w.X * s, groundY + w.Y * s);
        PointF[] SS(params PointF[] w) => w.Select(S).ToArray();

        using var pen = new Pen(color, MathF.Max(1.6f, 7 * s))
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var dim = Color.FromArgb(120, color);
        using var farPen = new Pen(dim, pen.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var propPen = new Pen(Color.FromArgb(85, color), MathF.Max(1.2f, 4 * s))
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(color);

        // Ground line.
        using (var groundPen = new Pen(Color.FromArgb(40, color), MathF.Max(1f, 2.5f * s)))
            g.DrawLine(groundPen, cx - 175 * s, groundY, cx + 175 * s, groundY);

        // ---- props (behind the body) ----
        if (p.Prop.HasFlag(Prop.ChairAtHands))
        {
            var h = nearArm[2];
            Chair(g, propPen, S, h.X - 54, h.X + 6, h.Y + 3, backLeft: true);
        }
        if (p.Prop.HasFlag(Prop.TableAboveHands))
        {
            var h = nearArm[2];
            g.DrawLine(propPen, S(new(h.X - 8, h.Y - 3)), S(new(h.X + 120, h.Y - 3)));
            g.DrawLine(propPen, S(new(h.X - 2, h.Y - 3)), S(new(h.X - 2, 0)));
            g.DrawLine(propPen, S(new(h.X + 114, h.Y - 3)), S(new(h.X + 114, 0)));
        }
        if (p.Prop.HasFlag(Prop.ChairUnderHip))
        {
            var h = W(hip);
            float seat = h.Y + 7;
            Chair(g, propPen, S, h.X - 44, h.X + 14, seat, backLeft: true);
        }
        if (p.Prop.HasFlag(Prop.ChairUnderFoot))
        {
            var a = W(nl.ankle.Y < fl.ankle.Y ? nl.ankle : fl.ankle);
            Chair(g, propPen, S, a.X - 14, a.X + 44, a.Y + 6, backLeft: false);
        }
        if (p.Prop.HasFlag(Prop.BarAtHands))
        {
            var h = nearArm[2];
            g.DrawLine(propPen, S(new(h.X - 70, h.Y)), S(new(h.X + 70, h.Y)));
            g.DrawLine(propPen, S(new(h.X - 70, h.Y)), S(new(h.X - 70, h.Y - 14)));
            g.DrawLine(propPen, S(new(h.X + 70, h.Y)), S(new(h.X + 70, h.Y - 14)));
        }
        if (p.Prop.HasFlag(Prop.DoorFrame))
        {
            // The door frame seen edge-on: a post just beyond the hands, floor to lintel, with the door opening behind it.
            float x = nearArm[2].X + 4;
            const float top = -282;
            g.DrawLine(propPen, S(new(x, 0)), S(new(x, top)));
            g.DrawLine(propPen, S(new(x + 12, 0)), S(new(x + 12, top)));
            g.DrawLine(propPen, S(new(x - 4, top)), S(new(x + 16, top)));
        }
        if (p.Prop.HasFlag(Prop.ParallelBars))
        {
            var h = nearArm[2];
            float y = h.Y + 3;
            g.DrawLine(propPen, S(new(h.X - 60, y)), S(new(h.X + 60, y)));
            g.DrawLine(propPen, S(new(h.X - 50, y)), S(new(h.X - 50, 0)));
            g.DrawLine(propPen, S(new(h.X + 50, y)), S(new(h.X + 50, 0)));
        }
        if (p.Prop.HasFlag(Prop.TableUnderHips))
        {
            // Hips at the table edge, upper body along the top (whichever side the shoulders are on).
            var h = W(hip);
            var sh = W(shoulder);
            float y = MathF.Max(h.Y, sh.Y) + 9;
            float dir = sh.X >= h.X ? 1 : -1;
            float x0 = h.X - dir * 4, x1 = h.X + dir * 130;
            g.DrawLine(propPen, S(new(x0, y)), S(new(x1, y)));
            g.DrawLine(propPen, S(new(x0 + dir * 6, y)), S(new(x0 + dir * 6, 0)));
            g.DrawLine(propPen, S(new(x1 - dir * 6, y)), S(new(x1 - dir * 6, 0)));
        }
        if (p.Prop.HasFlag(Prop.DeskUnderHands))
        {
            var h = nearArm[2];
            float y = h.Y + 3;
            g.DrawLine(propPen, S(new(h.X - 14, y)), S(new(h.X + 96, y)));
            g.DrawLine(propPen, S(new(h.X - 8, y)), S(new(h.X - 8, 0)));
            g.DrawLine(propPen, S(new(h.X + 90, y)), S(new(h.X + 90, 0)));
        }
        if (p.Prop.HasFlag(Prop.BenchUnderFeet))
        {
            var a = W(nl.ankle.Y < fl.ankle.Y ? nl.ankle : fl.ankle);
            Chair(g, propPen, S, a.X - 48, a.X + 16, a.Y + 6, backLeft: true);
        }
        if (p.Prop.HasFlag(Prop.FootAnchor))
        {
            // A padded block pinning the heels (couch edge, strap, partner's hands).
            var a = W(nl.ankle.Y > fl.ankle.Y ? nl.ankle : fl.ankle);
            using var pad = new SolidBrush(Color.FromArgb(70, color));
            var tl = S(new(a.X - 22, a.Y - 26));
            g.FillRectangle(pad, tl.X, tl.Y, 44 * s, 16 * s);
        }


        // ---- far limbs (dimmed for depth) ----
        g.DrawLines(farPen, SS(farArm));
        g.DrawLines(farPen, SS(W(hip), W(fl.knee), W(fl.ankle), W(fl.toe)));

        // ---- torso and head ----
        g.DrawLines(pen, SS(W(hip), W(mid), W(neck), W(headBase)));
        var hc = S(W(headC));
        float r = HeadR * s;
        g.FillEllipse(fill, hc.X - r, hc.Y - r, 2 * r, 2 * r);

        // ---- near limbs ----
        g.DrawLines(pen, SS(W(hip), W(nl.knee), W(nl.ankle), W(nl.toe)));
        g.DrawLines(pen, SS(nearArm));

        if (p.Pulse > 0.01f)
        {
            var c = S(W(hip));
            float rr = (6 + 9 * p.Pulse) * s;
            using var ring = new Pen(Color.FromArgb((int)(50 + 180 * p.Pulse), color), MathF.Max(1.2f, 3 * s));
            g.DrawEllipse(ring, c.X - rr, c.Y - rr, 2 * rr, 2 * rr);
        }

        if (p.Prop.HasFlag(Prop.StrapToFoot))
        {
            var toe = W(nl.toe.Y < fl.toe.Y ? nl.toe : fl.toe);
            using var strap = new Pen(Color.FromArgb(150, color), MathF.Max(1f, 2.5f * s));
            g.DrawLine(strap, S(nearArm[2]), S(toe));
        }
        if (p.Prop.HasFlag(Prop.BandToAnchor) && p.Anchor is PointF anchor)
        {
            // Resistance band: a thinner, warmer line so it reads as "elastic", with a small knot at the anchor.
            var bandColor = Color.FromArgb(220, 240, 170, 90);
            using var band = new Pen(bandColor, MathF.Max(1.2f, 3.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(band, S(nearArm[2]), S(anchor));
            var k = S(anchor);
            using var knot = new SolidBrush(bandColor);
            g.FillEllipse(knot, k.X - 4 * s, k.Y - 4 * s, 8 * s, 8 * s);
        }
        if (p.Prop.HasFlag(Prop.AbWheel))
        {
            var h = nearArm[2];
            const float R = 11;
            var c = S(new(h.X, -R));
            g.DrawEllipse(pen, c.X - R * s, c.Y - R * s, 2 * R * s, 2 * R * s);
            g.FillEllipse(fill, c.X - 2.5f * s, c.Y - 2.5f * s, 5 * s, 5 * s);
        }
    }

    /// <summary>
    /// Maps a world point (design units, ground at y = 0) to the screen, for drawing extra props in an
    /// exercise's own animation. Matches Draw() exactly for Fixed poses and for any world-space point.
    /// </summary>
    public static PointF Project(RectangleF area, PointF world)
    {
        float s = area.Height / DesignHeight;
        float cx = area.Left + area.Width / 2, groundY = area.Bottom - 12 * s;
        return new PointF(cx + world.X * s, groundY + world.Y * s);
    }

    /// <summary>Screen pixels per design unit for this area (for line widths / sizes of extra props).</summary>
    public static float Scale(RectangleF area) => area.Height / DesignHeight;

    static void Chair(Graphics g, Pen pen, Func<PointF, PointF> S, float x0, float x1, float seatY, bool backLeft)
    {
        g.DrawLine(pen, S(new(x0, seatY)), S(new(x1, seatY)));
        g.DrawLine(pen, S(new(x0 + 3, seatY)), S(new(x0 + 3, 0)));
        g.DrawLine(pen, S(new(x1 - 3, seatY)), S(new(x1 - 3, 0)));
        float bx = backLeft ? x0 + 3 : x1 - 3;
        g.DrawLine(pen, S(new(bx, seatY)), S(new(bx, seatY - 58)));
    }
}
