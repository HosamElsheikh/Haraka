using System.Drawing.Drawing2D;
using static Haraka.Exercises;

namespace Haraka;

/// <summary>Squat progression: assisted squat → split squats → shrimp squats.</summary>
public static class SquatMoves
{
    public static readonly Exercise AssistedSquat = Side("Assisted squat",
        "Stand close to a door frame, feet about shoulder-width, and hold the edge with both hands. Sit your hips back and " +
        "down into a deep squat, using your arms only for balance, then stand back up. Keep your heels on the floor and your " +
        "knees pointing the same way as your toes.",
        Category.Legs,
        (t, _) =>
        {
            float v = Rep(t, 1.8f, 0.4f, 1.3f, 0.5f);    // 0 = standing, 1 = bottom of the squat
            var hip = new PointF(Lerp(-2, -40, v), Lerp(-117, -44, v));
            var (th, sh) = Leg(hip, new PointF(2, -4));
            var (fth, fsh) = Leg(hip, new PointF(-1, -4));
            var hand = new PointF(50, -136);
            return new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y,
                Torso = Lerp(178, 156, v), Head = 18 * v,
                NearThigh = th, NearShin = sh, NearFlex = -sh,
                FarThigh = fth, FarShin = fsh, FarFlex = -fsh,
                NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y + 3), ElbowBend = -1,
                Prop = Prop.DoorFrame,
            };
        }, seconds: 45);

    public static readonly Exercise SplitSquat = Side("Split squat",
        "Stand in a long staggered stance, about a leg-length apart, with the back heel up. Lower straight down until the back " +
        "knee almost touches the floor, then push up through the front foot. Keep your chest up and the front knee in line " +
        "with your toes. Switch legs halfway.",
        Category.Legs,
        (t, _) =>
        {
            float v = Rep(t, 1.6f, 0.3f, 1.1f, 0.5f);    // slow lowering, brief pause just above the floor
            var hip = new PointF(Lerp(-6, -10, v), Lerp(-104, -65, v));
            return Staggered(hip, front: new PointF(42, -4), back: new PointF(-66, -10), backToe: 40) with
            {
                Torso = Lerp(180, 175, v),
                ArmsRelative = true, NearArm = -40, NearFore = 30, FarArm = -44, FarFore = 26,
            };
        }, seconds: 60, twoSided: true);

    public static readonly Exercise BulgarianSplitSquat = new Exercise("Bulgarian split squat",
        "Stand a long step in front of a stable bench or step and rest the top of your back foot on it. Bend your front knee " +
        "to lower the back knee toward the floor, then drive up through the front heel. Keep most of your weight on the front " +
        "leg and the front heel down. Switch legs halfway.",
        Category.Legs, 60, true, DrawBulgarian) with { Needs = Gear.Bench };

    public static readonly Exercise BeginnerShrimpSquat = Shrimp("Beginner shrimp squat",
        "Stand on one leg with the other knee bent and that foot behind you, arms reaching forward for balance. Bend the " +
        "standing leg and lower until the back knee and toes touch the floor together, then stand back up. Lean forward as " +
        "much as you need to. Switch legs halfway.", 0);

    public static readonly Exercise IntermediateShrimpSquat = Shrimp("Intermediate shrimp squat",
        "Stand on one leg, the other knee bent behind you, arms forward. Lower slowly until only the back knee touches the " +
        "floor, keeping that foot up off the ground, then stand up without pushing off with the toes. Switch legs halfway.", 1);

    public static readonly Exercise AdvancedShrimpSquat = Shrimp("Advanced shrimp squat",
        "Stand on one leg and hold the other foot behind you, heel near your glutes, with the free arm reaching forward. " +
        "Lower under control until the back knee touches the floor, then drive back up without letting go of the foot. " +
        "Switch legs halfway.", 2);

    // ---------- helpers ----------

    /// <summary>Thigh and shin angles that put the ankle at `ankle` with the knee bending forward.</summary>
    static (float th, float sh) Leg(PointF hip, PointF ankle) => SideFigure.Ik(hip, ankle, SideFigure.Thigh, SideFigure.Shin, 1);

    /// <summary>Split stance: near leg in front (foot flat), far leg behind on its toes.</summary>
    static SidePose Staggered(PointF hip, PointF front, PointF back, float backToe)
    {
        var (th, sh) = Leg(hip, front);
        var (bth, bsh) = Leg(hip, back);
        return new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = 180,
            NearThigh = th, NearShin = sh, NearFlex = -sh,
            FarThigh = bth, FarShin = bsh, FarFlex = backToe - 90 - bsh,
        };
    }

    // ---------- Bulgarian split squat: rear foot on a bench (drawn here, without a backrest) ----------

    static readonly PointF RearAnkle = new(-80, -61);
    const float BenchTop = -52, BenchBack = -128, BenchFront = -66;

    static SidePose BulgarianPose(float t)
    {
        float v = Rep(t, 1.7f, 0.3f, 1.2f, 0.5f);
        var hip = new PointF(Lerp(-4, -14, v), Lerp(-108, -62, v));
        var p = Staggered(hip, front: new PointF(34, -4), back: RearAnkle, backToe: 0);
        // Laces on the bench: the rear foot points backward, resting flat on the seat.
        return p with
        {
            FarFlex = -84 - 90 - p.FarShin,
            Torso = Lerp(178, 164, v), Head = 6 * v,
            ArmsRelative = true, NearArm = -40, NearFore = 30, FarArm = -44, FarFore = 26,
        };
    }

    static void DrawBulgarian(Graphics g, RectangleF area, float t, Color color)
    {
        const float half = 30;
        var p = BulgarianPose(t % half);
        if (t >= half) p = p.SwapSides();

        float s = SideFigure.Scale(area);
        using var pen = new Pen(Color.FromArgb(85, color), MathF.Max(1.2f, 4 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        PointF P(float x, float y) => SideFigure.Project(area, new PointF(x, y));
        g.DrawLine(pen, P(BenchBack, BenchTop), P(BenchFront, BenchTop));
        g.DrawLine(pen, P(BenchBack + 6, BenchTop), P(BenchBack + 6, 0));
        g.DrawLine(pen, P(BenchFront - 6, BenchTop), P(BenchFront - 6, 0));
        SideFigure.Draw(g, area, p, color);
    }

    // ---------- shrimp squats ----------

    /// <param name="level">0 = beginner (knee and toes touch down together), 1 = intermediate (only the knee touches,
    /// foot stays up), 2 = advanced (rear foot held in the hand).</param>
    static Exercise Shrimp(string name, string text, int level) => Side(name, text, Category.Legs,
        (t, _) =>
        {
            float v = Rep(t, 2.0f, 0.4f, 1.4f, 0.6f);   // 2 s down, short pause on the knee, 1.4 s up
            var ankle = new PointF(14, -4);              // standing foot

            // Rear leg (far side): thigh roughly vertical, the shin decides what touches the floor.
            float rearThigh = level == 2 ? Lerp(-4, -8, v) : Lerp(-6, -10, v);
            float rearShin = level switch
            {
                0 => Lerp(-104, -90, v),      // shin lands flat: knee and toes down together
                1 => Lerp(-112, -126, v),     // knee down, foot kept up
                _ => Lerp(-172, -168, v),     // heel pulled toward the glutes
            };
            float bottomY = -4 - SideFigure.Thigh * SideFigure.Dir(rearThigh).Y;   // rear knee just touching the floor
            var hip = new PointF(Lerp(10, level == 2 ? -6 : -10, v), Lerp(-117, bottomY, v));
            var (th, sh) = Leg(hip, ankle);
            float torso = level == 2 ? Lerp(176, 152, v) : Lerp(176, 130, v);

            var p = new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = 16 * v,
                NearThigh = th, NearShin = sh, NearFlex = -sh,
                FarThigh = rearThigh, FarShin = rearShin,
                FarFlex = -88,                           // toes pointed, in line with the shin
                NearArm = Lerp(60, 96, v), NearFore = Lerp(66, 100, v),
                FarArm = Lerp(56, 92, v), FarFore = Lerp(62, 96, v),
            };
            if (level == 2)
            {
                // The far hand holds the rear foot; the near arm reaches forward for balance.
                var knee = SideFigure.Along(hip, rearThigh, SideFigure.Thigh);
                var rearAnkle = SideFigure.Along(knee, rearShin, SideFigure.Shin);
                p.FarHand = new PointF(rearAnkle.X + 2, rearAnkle.Y + 2);
                p.ElbowBend = 1;
            }
            return p;
        }, seconds: 60, twoSided: true);

    /// <summary>
    /// Wall sit: back flat against a wall, slide down until the thighs are level, as if sitting on an invisible chair.
    /// A quad and endurance hold; also called "maboo" in some gyms. The wall is drawn behind the back.
    /// </summary>
    public static readonly Exercise WallSit = new("Wall sit",
        "Back flat against a wall, feet hip-width apart and about two foot-lengths out. Slide down until your thighs are " +
        "level with the floor, knees right above your ankles, as if sitting on an invisible chair. Hands on your thighs, " +
        "breathe steadily and hold. Too hard? Stop higher up; only go as low as your knees are happy with.",
        Category.Legs, 45, false, (g, area, t, col) =>
        {
            float v = Hold(t, 45);
            const float wallX = -50, ankleX = 22;
            var hip = new PointF(wallX + 19, Lerp(-112, -58, v));   // the head (radius 17) just touches the wall
            var ankle = new PointF(ankleX, -4);
            var (th, sh) = SideFigure.Ik(hip, ankle, SideFigure.Thigh, SideFigure.Shin, 1);
            var knee = SideFigure.Along(hip, th, SideFigure.Thigh);
            var p = new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y, Torso = 180, Head = 0,
                NearThigh = th, NearShin = sh, NearFlex = -sh,
                FarThigh = th, FarShin = sh, FarFlex = -sh,
                NearHand = new PointF(knee.X - 10, knee.Y - 6), FarHand = new PointF(knee.X - 13, knee.Y - 5), ElbowBend = -1,
            };
            float s = SideFigure.Scale(area);
            using (var pen = new Pen(Color.FromArgb(85, col), MathF.Max(1.2f, 4 * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(pen, SideFigure.Project(area, new PointF(wallX, 0)), SideFigure.Project(area, new PointF(wallX, -282)));
            SideFigure.Draw(g, area, p, col);
        }) { Hold = true };
}
