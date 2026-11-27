using System.Drawing.Drawing2D;

namespace Haraka;

/// <summary>Core progressions: anti-extension (plank → ab wheel), anti-rotation (side planks, Pallof), back extension.</summary>
public static class CoreMoves
{
    // ===== Anti-extension =====

    public static readonly Exercise LongLeverPlank = Exercises.Side("Long-lever plank",
        "Set up like a forearm plank, then walk your elbows forward so they sit well ahead of your shoulders. " +
        "Hold one straight line from head to heels, glutes squeezed and ribs pulled down. Stop if your lower back starts to sag.",
        Category.Core,
        (t, _) =>
        {
            // Elbows ~24 units ahead of the shoulders: the body sits lower and the lever is longer than a normal plank.
            const float beta0 = 9.7f;
            float beta = beta0 + 0.5f * Exercises.Wave(t, 5f);
            var ankle = new PointF(-128, -8);
            var u0 = SideFigure.Dir(90 + beta0);
            var sh0 = new PointF(ankle.X + u0.X * 196, ankle.Y + u0.Y * 196);
            var hand = new PointF(sh0.X + 24 + 40, -4);
            var u = SideFigure.Dir(90 + beta);
            var hip = new PointF(ankle.X + u.X * 116, ankle.Y + u.Y * 116);
            return new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = 90 + beta, Head = -6,
                NearThigh = beta - 90, NearShin = beta - 90, NearFlex = 40 - beta,
                FarThigh = beta - 90, FarShin = beta - 90, FarFlex = 40 - beta,
                NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = -1,
            };
        }, seconds: 45) with { Hold = true };

    public static readonly Exercise KneelingAbWheel = Exercises.Side("Kneeling ab wheel rollouts",
        "Kneel on something soft, hands on the wheel under your shoulders, hips pushed forward so you're straight from knees " +
        "to head. With straight arms, slowly roll out as far as you can keep your back flat, then pull the wheel back with your abs. " +
        "Keep your tailbone slightly tucked and don't let your hips bend or your lower back dip.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 2.0f, 0.5f, 1.8f, 0.6f);   // 0 = wheel under the shoulders, 1 = rolled out
            var knee = new PointF(-80, -3);
            float phi = Exercises.Lerp(40, 14, v);                  // body line above horizontal, knees → shoulders
            float thigh = phi - 90, torso = phi + 90;               // hips stay extended: thigh and torso in one line
            var hip = SideFigure.Along(knee, thigh + 180, SideFigure.Thigh);
            var sh = SideFigure.Along(hip, torso, SideFigure.HipToShoulder);
            const float R = 11, arm = 83.9f;
            float dy = MathF.Min(-R - sh.Y, arm - 0.1f);
            var hand = new PointF(sh.X + MathF.Sqrt(arm * arm - dy * dy), -R);
            return new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = -16,
                NearThigh = thigh, NearShin = -90, NearFlex = -90,
                FarThigh = thigh - 2, FarShin = -90, FarFlex = -90,
                NearHand = hand, FarHand = new PointF(hand.X - 2, hand.Y), ElbowBend = 1,
                Prop = Prop.AbWheel,
            };
        }, seconds: 45) with { Needs = Gear.AbWheel };

    // ===== Anti-rotation =====

    public static readonly Exercise SidePlankKnees = new("Side plank (knees)",
        "Lie on your side propped on your forearm, elbow right under your shoulder, knees bent and stacked. " +
        "Lift your hips until you're one straight line from knees to head, and hold. Don't let your hips sag or roll forward.",
        Category.Core, 60, true, (g, a, t, c) => DrawSidePlank(g, a, t, c, 60, knees: true)) { Hold = true };

    public static readonly Exercise SidePlank = new("Side plank",
        "Lie on your side, elbow under your shoulder, feet stacked. Lift your hips so you're one straight line from feet " +
        "to head, top arm reaching up or resting on your hip. Push the floor away so you don't sink into your shoulder.",
        Category.Core, 60, true, (g, a, t, c) => DrawSidePlank(g, a, t, c, 60, knees: false)) { Hold = true };

    public static readonly Exercise PallofPress = new("Banded Pallof press",
        "Anchor a band at chest height and stand side-on to it, feet shoulder-width, knees soft, both hands holding it at " +
        "your chest. Press straight out, pause while you resist being pulled round, then bring it back in slowly. " +
        "Keep your hips and shoulders facing forward the whole time.",
        Category.Core, 60, true, Pallof) { Needs = Gear.Band };

    // ===== Back extension =====

    public static readonly Exercise ArchBodyHold = Exercises.Side("Arch body hold",
        "Lie face down, legs together, arms stretched overhead. Squeeze your glutes and upper back to lift your arms, chest " +
        "and legs a little off the floor, so only your belly and hips stay down. Keep your neck long, eyes on the floor, and breathe steadily.",
        Category.Core,
        (t, d) =>
        {
            float v = Exercises.Hold(t, d);
            return Exercises.Prone with
            {
                X = -18, Torso = 90 + 8 * v, Chest = 11 * v, Head = -6 * v,
                NearArm = Exercises.Lerp(92, 111, v), NearFore = Exercises.Lerp(92, 112, v),
                FarArm = Exercises.Lerp(91, 109, v), FarFore = Exercises.Lerp(91, 110, v),
                NearThigh = Exercises.Lerp(-90, -102, v), NearShin = Exercises.Lerp(-90, -104, v),
                FarThigh = Exercises.Lerp(-90, -101, v), FarShin = Exercises.Lerp(-90, -103, v),
            };
        }, seconds: 45) with { Hold = true };

    public static readonly Exercise ReverseHyper = Exercises.Side("Reverse hyperextension",
        "Lie face down on a sturdy table or high bench that can't tip, hips right at the edge, legs hanging down, and hold on. " +
        "Squeeze your glutes to lift your straight legs until they line up with your body, then lower them slowly. " +
        "Don't swing or arch past straight.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.3f, 0.8f, 2.0f, 0.5f);
            var hip = new PointF(0, -104);
            var sh = SideFigure.Along(hip, 90, SideFigure.HipToShoulder);
            float leg = Exercises.Lerp(-36, -90, v);
            var hand = new PointF(sh.X + 30, -91);
            return new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = 90, Head = -8,
                NearThigh = leg, NearShin = leg, NearFlex = -90,
                FarThigh = leg + 2, FarShin = leg + 2, FarFlex = -90,
                NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y + 1), ElbowBend = -1,
                Prop = Prop.TableUnderHips,
            };
        }, seconds: 45) with { Needs = Gear.Table };

    // ---------- drawing ----------

    /// <summary>
    /// Banded Pallof press, side view: the band runs from the hands to a door-frame anchor beside the body at chest height.
    /// First half the anchor is on the far side (behind the figure), second half on the near side.
    /// </summary>
    static void Pallof(Graphics g, RectangleF area, float t, Color color)
    {
        const float half = 30;
        bool second = t >= half;
        float tt = t % half;
        float v = Exercises.Rep(tt, 1.2f, 2.0f, 1.2f, 0.6f);   // 0 = hands at chest, 1 = arms pressed out

        const float th = 14, sh = -8;                          // athletic stance: knees soft
        var hip = new PointF(-30, -(SideFigure.Thigh * MathF.Cos(th * MathF.PI / 180) + SideFigure.Shin * MathF.Cos(sh * MathF.PI / 180)));
        const float torso = 176;
        var shoulder = SideFigure.Along(hip, torso, SideFigure.HipToShoulder);
        var chest = new PointF(shoulder.X + 20, shoulder.Y + 20);
        var reach = new PointF(shoulder.X + 81, shoulder.Y + 10);
        var hand = new PointF(Exercises.Lerp(chest.X, reach.X, v), Exercises.Lerp(chest.Y, reach.Y, v));
        var anchor = new PointF(hip.X - 16, chest.Y);

        var p = new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Chest = 4, Head = -2,
            NearThigh = th, NearShin = sh, NearFlex = -sh,
            FarThigh = th - 3, FarShin = sh - 3, FarFlex = 3 - sh,
            NearHand = hand, FarHand = new PointF(hand.X - 2, hand.Y + 1), ElbowBend = -1,
            Prop = Prop.BandToAnchor, Anchor = anchor,
        };
        if (second) p = p.SwapSides();

        if (!second) DoorPost(g, area, anchor.X, color);
        SideFigure.Draw(g, area, p, color);
        if (second)
        {
            DoorPost(g, area, anchor.X, color);
            // Redraw the band on top of the near-side post.
            float s = SideFigure.Scale(area);
            using var band = new Pen(Color.FromArgb(220, 240, 170, 90), MathF.Max(1.2f, 3.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(band, SideFigure.Project(area, hand), SideFigure.Project(area, anchor));
        }
    }

    static void DoorPost(Graphics g, RectangleF area, float x, Color color)
    {
        float s = SideFigure.Scale(area);
        using var pen = new Pen(Color.FromArgb(70, color), MathF.Max(1.2f, 4 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        const float top = -282;
        PointF P(float px, float py) => SideFigure.Project(area, new PointF(px, py));
        g.DrawLine(pen, P(x - 6, 0), P(x - 6, top));
        g.DrawLine(pen, P(x + 6, 0), P(x + 6, top));
        g.DrawLine(pen, P(x - 10, top), P(x + 10, top));
    }

    /// <summary>
    /// Side plank seen from the front: the body is a diagonal from the feet (or knees) up to the head, the lower forearm
    /// on the floor under the shoulder (pointing at the viewer, so it looks short). The hips rise into the line at the
    /// start of each side and come down at the end. The second side is the mirror image.
    /// </summary>
    static void DrawSidePlank(Graphics g, RectangleF area, float t, Color color, int seconds, bool knees)
    {
        float half = seconds / 2f;
        bool mirror = t >= half;
        float tt = t % half;
        float lift = MathF.Min(Exercises.Smooth(tt / 2.5f), Exercises.Smooth((half - tt) / 1.5f));
        lift *= 0.97f + 0.03f * Exercises.Wave(tt, 5f);   // breathing

        float L = knees ? SideFigure.Thigh : SideFigure.Thigh + SideFigure.Shin;
        const float ShoulderHalf = 20, HipHalf = 8, Torso = 84, Contact = -4, ElbowY = -3;
        float ex = knees ? 62 : 82;
        var sb0 = new PointF(ex, ElbowY - SideFigure.Upper);   // lower shoulder straight above the elbow

        static PointF U(float deg) => new(MathF.Cos(deg * MathF.PI / 180), -MathF.Sin(deg * MathF.PI / 180));  // along the body, up-right
        static PointF N(float deg) => new(MathF.Sin(deg * MathF.PI / 180), MathF.Cos(deg * MathF.PI / 180));   // across it, toward the floor
        static PointF Add(PointF a, PointF b, float k) => new(a.X + b.X * k, a.Y + b.Y * k);

        // Straight-line angle so the lower foot/knee just touches the floor.
        float best = 15, bestErr = float.MaxValue;
        for (float al = 5; al < 50; al += 0.1f)
        {
            var nk0 = Add(Add(sb0, U(al), 4), N(al), -ShoulderHalf);
            var c = Add(Add(nk0, U(al), -(Torso + L)), N(al), 2.5f);
            float err = MathF.Abs(c.Y - Contact);
            if (err < bestErr) { bestErr = err; best = al; }
        }
        var neck = Add(Add(sb0, U(best), 4), N(best), -ShoulderHalf);

        // Hips: on the floor (lift 0) → in line (lift 1). Torso pivots about the neck, legs reach down to the floor.
        float lineHipY = neck.Y + Torso * MathF.Sin(best * MathF.PI / 180);
        float hipY = Exercises.Lerp(-4 - HipHalf, lineHipY, lift);
        float aT = MathF.Asin(Math.Clamp((hipY - neck.Y) / Torso, -1f, 1f)) * 180 / MathF.PI;
        var hip = Add(neck, U(aT), -Torso);
        float aL = best;
        for (int i = 0; i < 4; i++)
        {
            float cy = Contact - 2.5f * MathF.Cos(aL * MathF.PI / 180);
            aL = MathF.Asin(Math.Clamp((cy - hip.Y) / L, -1f, 1f)) * 180 / MathF.PI;
        }
        var cMid = Add(hip, U(aL), -L);

        var shC = Add(neck, U(aT), -4);
        var sb = Add(shC, N(aT), ShoulderHalf);
        var st = Add(shC, N(aT), -ShoulderHalf);
        float dy = MathF.Min(ElbowY - sb.Y, SideFigure.Upper - 0.01f);
        var elbow = new PointF(sb.X + MathF.Sqrt(SideFigure.Upper * SideFigure.Upper - dy * dy), ElbowY);
        var hb = Add(hip, N(aT), HipHalf);
        var ht = Add(hip, N(aT), -HipHalf);
        var cb = Add(cMid, N(aL), 2.5f);
        var ct = Add(cMid, N(aL), -2.5f);

        // Top arm: hand on the hip (knee version), or rising from the hip to point at the ceiling.
        var tHand = Add(ht, N(aT), -7);
        PointF TopElbow()
        {
            PointF best2 = default; float bestD = float.MaxValue;
            foreach (int bend in new[] { 1, -1 })
            {
                var (a1, _) = SideFigure.Ik(st, tHand, SideFigure.Upper, SideFigure.Fore, bend);
                var e = SideFigure.Along(st, a1, SideFigure.Upper);
                var n = N(aT);
                float d = (e.X - st.X) * n.X + (e.Y - st.Y) * n.Y;   // prefer the elbow away from the body
                if (d < bestD) { bestD = d; best2 = e; }
            }
            return best2;
        }
        var tElbow = TopElbow();
        var tHandReal = SideFigure.Along(tElbow, SideFigure.AngleOf(tHand.X - tElbow.X, tHand.Y - tElbow.Y), SideFigure.Fore);
        if (!knees)
        {
            // Straight arm sweeping from resting along the body (hand on the thigh) up to the ceiling, once the hips are up.
            float armUp = MathF.Min(Exercises.Smooth((tt - 1.2f) / 2f), Exercises.Smooth((half - 0.3f - tt) / 1.2f));
            float rest = SideFigure.AngleOf(ht.X - st.X, ht.Y - st.Y);
            if (rest > 0) rest -= 360;
            float ang = Exercises.Lerp(rest, -180, armUp);
            tElbow = SideFigure.Along(st, ang, SideFigure.Upper);
            tHandReal = SideFigure.Along(tElbow, ang, SideFigure.Fore);
        }

        // ---- draw ----
        float s = SideFigure.Scale(area);
        PointF P(PointF w) => SideFigure.Project(area, new PointF(mirror ? -w.X : w.X, w.Y));
        using var pen = new Pen(color, MathF.Max(1.6f, 7 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var dimPen = new Pen(Color.FromArgb(120, color), pen.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(color);
        using (var ground = new Pen(Color.FromArgb(40, color), MathF.Max(1f, 2.5f * s)))
            g.DrawLine(ground, SideFigure.Project(area, new PointF(-175, 0)), SideFigure.Project(area, new PointF(175, 0)));

        if (knees)
        {
            // Lower legs folded back behind the knees (pointing away from the viewer): short, dimmed.
            var bAnk = new PointF(cb.X - 30, Contact);
            var tAnk = new PointF(cb.X - 32, Contact - 8);
            g.DrawLines(dimPen, new[] { P(ct), P(tAnk), P(new PointF(tAnk.X - 10, tAnk.Y - 2)) });
            g.DrawLines(dimPen, new[] { P(cb), P(bAnk), P(new PointF(bAnk.X - 11, bAnk.Y)) });
            g.DrawLine(pen, P(hb), P(cb));
            g.DrawLine(pen, P(ht), P(ct));
        }
        else
        {
            // Straight legs to stacked feet (the feet point at the viewer, so they barely show).
            g.DrawLine(pen, P(hb), P(cb));
            g.DrawLine(pen, P(ht), P(ct));
        }
        g.DrawLine(pen, P(hb), P(ht));
        g.DrawLine(pen, P(hip), P(neck));
        g.DrawLine(pen, P(sb), P(st));

        // Supporting arm: upper arm down to the elbow on the floor, forearm toward the viewer (foreshortened) + fist.
        g.DrawLine(pen, P(sb), P(elbow));
        var fist = new PointF(elbow.X + 9, ElbowY + 1);
        g.DrawLine(pen, P(elbow), P(fist));
        var fp = P(fist);
        float fr = 5 * s;
        g.FillEllipse(fill, fp.X - fr, fp.Y - fr, 2 * fr, 2 * fr);

        g.DrawLines(pen, new[] { P(st), P(tElbow), P(tHandReal) });

        var headBase = Add(neck, U(aT), 7);
        var headC = Add(neck, U(aT), 7 + SideFigure.HeadR);
        g.DrawLine(pen, P(neck), P(headBase));
        var hc = P(headC);
        float r = SideFigure.HeadR * s;
        g.FillEllipse(fill, hc.X - r, hc.Y - r, 2 * r, 2 * r);
    }
}
