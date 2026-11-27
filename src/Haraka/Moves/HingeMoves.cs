using System.Drawing.Drawing2D;
using static Haraka.Exercises;

namespace Haraka;

/// <summary>Hip hinges and the Nordic curl family (hamstrings, Category.Legs).</summary>
public static class HingeMoves
{
    public static readonly Exercise RomanianDeadlift = Side("Romanian deadlift",
        "Feet hip-width, knees soft, arms hanging in front of your thighs. Push your hips back and hinge forward with a flat " +
        "back, hands drifting down toward your shins, until you feel your hamstrings. Drive your hips forward to stand tall; " +
        "don't round your back or turn it into a squat.",
        Category.Legs,
        (t, _) =>
        {
            float v = Rep(t, 2.0f, 0.4f, 1.4f, 0.6f);   // 0 = standing, 1 = bottom of the hinge
            const float ax = 20;                         // ankles stay planted here
            float th = Lerp(3, 24, v), sh = Lerp(0, -1, v);
            var knee = new PointF(ax - SideFigure.Shin * SideFigure.Dir(sh).X, -SideFigure.Shin * SideFigure.Dir(sh).Y);
            var hip = new PointF(knee.X - SideFigure.Thigh * SideFigure.Dir(th).X, knee.Y - SideFigure.Thigh * SideFigure.Dir(th).Y);
            // Hands: front of the thighs at the top, just in front of the shins (below the knee) at the bottom.
            var top = new PointF(hip.X + 10, hip.Y + 2);
            var bottom = new PointF(ax + 22, -46);
            var hand = new PointF(Lerp(top.X, bottom.X, v), Lerp(top.Y, bottom.Y, v));
            return new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y,
                Torso = Lerp(180, 100, v), Head = -6 * v,
                NearThigh = th, NearShin = sh, NearFlex = -sh,
                FarThigh = th - 2, FarShin = sh - 1, FarFlex = 1 - sh,
                NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y + 1), ElbowBend = -1,
            };
        }, seconds: 45);

    public static readonly Exercise BandedNordicNegatives = Nordic("Banded Nordic curl negatives",
        "Kneel on a mat with your heels hooked under something solid and a band looped around your chest from an anchor behind " +
        "you. Keeping one straight line from knees to head, lower forward as slowly as you can, then catch yourself with your " +
        "hands and push back up. Squeeze your glutes so you don't fold at the hips.",
        band: true, full: false) with { Needs = Gear.Band | Gear.FootAnchor, Heavy = true };

    public static readonly Exercise BandedNordicCurls = Nordic("Banded Nordic curls",
        "Heels anchored, kneeling on a mat, band from behind looped around your chest. Lower slowly in one straight line from " +
        "knees to head, then pull yourself back up with your hamstrings while the band helps. Hips stay forward the whole way.",
        band: true, full: true) with { Needs = Gear.Band | Gear.FootAnchor, Heavy = true };

    public static readonly Exercise NordicNegatives = Nordic("Nordic curl negatives",
        "Kneel on a mat with your heels hooked under a heavy sofa or a Nordic strap. Body straight from knees to head, lower " +
        "forward as slowly as you can fight it, catch yourself in a push-up and push back to kneeling. Keep your glutes tight; " +
        "don't bend at the hips.",
        band: false, full: false) with { Needs = Gear.FootAnchor, Heavy = true };

    public static readonly Exercise NordicCurls = Nordic("Nordic curls",
        "Kneel with your heels anchored, body straight from knees to head. Lower forward under control as far as you can, then " +
        "curl yourself back up with your hamstrings without pushing off the floor. Glutes tight, hips forward.",
        band: false, full: true) with { Needs = Gear.FootAnchor, Heavy = true };

    // ---------- Nordic curl family ----------

    static readonly PointF Knee = new(-50, -7);       // knees on the mat
    static readonly PointF Anchor = new(-150, -185);  // band anchor in a closed door behind and above
    const float MatTop = -3;

    /// <summary>
    /// full = lower and curl back up with the hamstrings (hands only hover);
    /// otherwise a negative: slow lowering, catch in a push-up, push back up.
    /// </summary>
    static Exercise Nordic(string name, string text, bool band, bool full) =>
        new(name, text, Category.Legs, 45, false, (g, area, t, col) =>
        {
            var (p, chest) = NordicPose(t, full);
            float s = SideFigure.Scale(area);
            PointF P(float x, float y) => SideFigure.Project(area, new PointF(x, y));

            // Padded anchor resting on the backs of the ankles (couch edge / Nordic strap). Drawn here rather than with
            // Prop.FootAnchor, which floats a few units above a kneeling ankle.
            var ankle = SideFigure.Along(Knee, -90, SideFigure.Shin);
            using (var pad = new SolidBrush(Color.FromArgb(70, col)))
            {
                var tl = P(ankle.X - 22, ankle.Y - 20);
                g.FillRectangle(pad, tl.X, tl.Y, 44 * s, 16 * s);
            }
            // Exercise mat under knees and shins.
            using (var mat = new SolidBrush(Color.FromArgb(55, col)))
            {
                var tl = P(Knee.X - 84, MatTop);
                g.FillRectangle(mat, tl.X, tl.Y, 118 * s, -MatTop * s);
            }
            if (band)
            {
                // Closed door (edge-on) with the band anchor on its face.
                using var door = new Pen(Color.FromArgb(85, col), MathF.Max(1.2f, 4 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(door, P(Anchor.X - 2, 0), P(Anchor.X - 2, -282));
                g.DrawLine(door, P(Anchor.X - 12, 0), P(Anchor.X - 12, -282));
            }

            SideFigure.Draw(g, area, p, col);

            if (band)
            {
                var bandColor = Color.FromArgb(220, 240, 170, 90);
                using var pen = new Pen(bandColor, MathF.Max(1.2f, 3.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, P(chest.X, chest.Y), P(Anchor.X, Anchor.Y));
                // The loop around the chest.
                var across = SideFigure.Dir(p.Torso - 90);
                g.DrawLine(pen, P(chest.X - across.X * 9, chest.Y - across.Y * 9), P(chest.X + across.X * 9, chest.Y + across.Y * 9));
                var k = P(Anchor.X, Anchor.Y);
                using var knot = new SolidBrush(bandColor);
                g.FillEllipse(knot, k.X - 4 * s, k.Y - 4 * s, 8 * s, 8 * s);
            }
        });

    /// <summary>Pose at time t; theta = body line (knees → head): 180 = kneeling tall, ~110 = chest near the floor.</summary>
    static (SidePose pose, PointF chest) NordicPose(float t, bool full)
    {
        float theta, catchW;   // catchW: 0 = hands ready at the chest, 1 = hands on (or hovering over) the floor
        if (full)
        {
            const float P = 7f;   // lower 3.6 s, pause, curl up 2.4 s, reset
            float x = t % P;
            if (x < 0.4f) { theta = 178; }
            else if (x < 4.0f) theta = Lerp(178, 113, Lower((x - 0.4f) / 3.6f));
            else if (x < 4.3f) theta = 113;
            else if (x < 6.7f) theta = Lerp(113, 178, Smooth((x - 4.3f) / 2.4f));
            else theta = 178;
            catchW = Smooth((150 - theta) / 30f);
        }
        else
        {
            const float P = 6.6f;   // lower 3.6 s, catch, push-up bottom, push back, return to kneeling
            float x = t % P;
            if (x < 0.4f) { theta = 178; catchW = 0; }
            else if (x < 4.0f)
            {
                theta = Lerp(178, 118, Lower((x - 0.4f) / 3.6f));
                catchW = Smooth((148 - theta) / 30f);
            }
            else if (x < 4.6f) { theta = Lerp(118, 108, Smooth((x - 4.0f) / 0.6f)); catchW = 1; }   // absorb the catch
            else if (x < 5.4f)
            {
                theta = Lerp(108, 140, Smooth((x - 4.6f) / 0.8f));                                  // push off the floor
                catchW = 1 - Smooth((theta - 126) / 14f);
            }
            else if (x < 6.3f) { theta = Lerp(140, 178, Smooth((x - 5.4f) / 0.9f)); catchW = 0; }  // back to kneeling
            else { theta = 178; catchW = 0; }
        }

        var hip = SideFigure.Along(Knee, theta, SideFigure.Thigh);
        var shoulder = SideFigure.Along(Knee, theta, SideFigure.Thigh + SideFigure.HipToShoulder);
        // Hands ready in front of the chest (elbows down).
        var ready = SideFigure.Along(SideFigure.Along(shoulder, theta - 180, 22), theta - 90, 30);
        // Floor spot just ahead of where the shoulders arrive (full curls only hover above it).
        var floor = new PointF(Knee.X + 132, full ? -16 : -3);
        var hand = new PointF(Lerp(ready.X, floor.X, catchW), Lerp(ready.Y, floor.Y, catchW));

        float th = theta - 180;
        var pose = new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = theta, Head = -4,
            NearThigh = th, NearShin = -90, NearFlex = -90,
            FarThigh = th - 1.5f, FarShin = -90, FarFlex = -90,
            NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y + (catchW > 0.95f ? 0 : 1)), ElbowBend = -1,
        };
        return (pose, SideFigure.Along(hip, theta, 64));
    }

    /// <summary>Controlled lowering: eases in, keeps a steady slow pace, then gives way a little at the end.</summary>
    static float Lower(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return 0.75f * Smooth(x / 0.8f) + 0.25f * Smooth((x - 0.6f) / 0.4f);
    }
}
