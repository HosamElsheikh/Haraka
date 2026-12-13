namespace Haraka;

/// <summary>Joint angles (degrees) for the front-facing stick figure.</summary>
public struct Pose
{
    // Arms: 0 = hanging down, 90 = straight out to the side, 180 = straight up. Elbow adds to that.
    public float LShoulder, LElbow, RShoulder, RElbow;
    // Legs: hip = thigh angle outward, knee = how far the shin swings back toward the centre.
    public float LHip, LKnee, RHip, RKnee;
    public float LLift, RLift;   // 0..1 knee raise (marching)
    public float HeadTilt;       // + = ear toward right shoulder
    public float Lean;           // + = upper body leans right
    public float Shrug;          // shoulders lifted (px)
    public float Heel;           // heels lifted (px)
    public bool Band;            // resistance band stretched between the hands

    public static Pose Standing => new()
    {
        LShoulder = 8, RShoulder = 8,
        LHip = 6, RHip = 6, LKnee = 6, RKnee = 6,
    };
}

public enum Category { Warmup, Mobility, Strength, Legs, Core, LowerBack, Hamstring, Calf }

/// <summary>What kind of break this is; depends on the time of day (see TrayApp.KindForNow).</summary>
public enum BreakKind { Day, Strength, Finisher, Game, WakeUp }

/// <summary>Draws one animation frame. t = seconds since the exercise started.</summary>
public delegate void Animation(Graphics g, RectangleF area, float t, Color color);

/// <summary>TwoSided: halfway through you switch sides (a chime plays and the figure swaps legs/arms).</summary>
public sealed record Exercise(string Name, string Instructions, Category Category, int Seconds, bool TwoSided, Animation Draw)
{
    /// <summary>Equipment this exercise needs (Gear.None = bodyweight only).</summary>
    public Gear Needs { get; init; }

    /// <summary>Isometric hold (plank, support hold...): the dose is seconds held, not reps.</summary>
    public bool Hold { get; init; }

    /// <summary>Very demanding (Nordic curls): only in the end-of-day workout, and at most every third day.</summary>
    public bool Heavy { get; init; }
}

public static class Exercises
{
    // ---------- timing helpers ----------

    /// <summary>Smooth 0 → 1 → 0 over one period.</summary>
    public static float Wave(float t, float period) => (1 - MathF.Cos(2 * MathF.PI * t / period)) / 2;
    /// <summary>Smooth -1 → 1 → -1 over one period.</summary>
    public static float Sine(float t, float period) => MathF.Sin(2 * MathF.PI * t / period);
    public static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3 - 2 * x); }
    public static float Lerp(float a, float b, float v) => a + (b - a) * v;

    /// <summary>One repetition: ease in over `up` s, hold, ease out over `down` s, rest. Returns 0..1.</summary>
    public static float Rep(float t, float up, float hold, float down, float rest)
    {
        float x = t % (up + hold + down + rest);
        if (x < up) return Smooth(x / up);
        x -= up;
        if (x < hold) return 1;
        x -= hold;
        if (x < down) return 1 - Smooth(x / down);
        return 0;
    }

    /// <summary>Ease into a long hold, breathe a little deeper into it, ease out at the end.</summary>
    public static float Hold(float t, float duration)
    {
        float v = MathF.Min(Smooth(t / 3f), Smooth((duration - t) / 1.5f));
        return v * (0.9f + 0.1f * Wave(t, 5f));
    }

    // ---------- factories ----------

    internal static Exercise Front(string name, string text, Category c, Func<float, Pose> pose, int seconds = 30) =>
        new(name, text, c, seconds, false, (g, a, t, col) => StickFigure.Draw(g, a, pose(t), col));

    /// <param name="pose">(t, duration) → pose. For two-sided exercises t restarts and duration halves for each side.</param>
    internal static Exercise Side(string name, string text, Category c, Func<float, float, SidePose> pose, int seconds = 30, bool twoSided = false)
    {
        float half = seconds / 2f;
        return new(name, text, c, seconds, twoSided, (g, a, t, col) =>
        {
            var p = twoSided ? pose(t % half, half) : pose(t, seconds);
            if (twoSided && t >= half) p = p.SwapSides();
            SideFigure.Draw(g, a, p, col);
        });
    }

    // Common side-view positions.
    internal static SidePose Prone => new()     // lying face down, head to the right
    {
        Torso = 90, Lift = 6,
        NearThigh = -90, NearShin = -90, NearFlex = -90,
        FarThigh = -90, FarShin = -90, FarFlex = -90,
    };

    internal static SidePose Supine => new()    // lying on the back, head to the left, looking up
    {
        Torso = -90, Head = -24, Lift = 6,
        NearThigh = 90, NearShin = 90, FarThigh = 90, FarShin = 90,
        NearArm = 90, NearFore = 90, FarArm = 90, FarFore = 90,
    };

    internal static SidePose AllFours(float x) => new()
    {
        Torso = 106, X = x, ElbowBend = -1,
        NearThigh = 0, NearShin = -90, NearFlex = -90,
        FarThigh = -2, FarShin = -90, FarFlex = -90,
        NearHand = new PointF(x + 79, 0), FarHand = new PointF(x + 76, 0),
    };

    // ---------- the catalog ----------

    /// <summary>
    /// Every exercise the app knows: the built-in list below plus each <c>public static readonly Exercise</c> field
    /// declared on a class whose name ends in "Moves" (SquatMoves, CoreMoves, ...). New move files join automatically.
    /// </summary>
    public static IReadOnlyList<Exercise> Catalog => _catalog ??= BuildCatalog();
    static List<Exercise>? _catalog;

    static List<Exercise> BuildCatalog()
    {
        var list = new List<Exercise>(All);
        var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        foreach (var t in typeof(Exercises).Assembly.GetTypes()
                     .Where(t => t.IsClass && t.Name.EndsWith("Moves", StringComparison.Ordinal))
                     .OrderBy(t => t.Name, StringComparer.Ordinal))
            foreach (var f in t.GetFields(flags).Where(f => f.FieldType == typeof(Exercise)).OrderBy(f => f.MetadataToken))
                if (f.GetValue(null) is Exercise e && !list.Contains(e))
                    list.Add(e);
        // Exercises done lying, kneeling or with your hands on the floor: left out in office mode.
        return list.Select(e => FloorNames.Contains(e.Name) ? e with { Needs = e.Needs | Gear.Floor } : e).ToList();
    }

    /// <summary>Lying, kneeling or hands on the floor (office mode leaves these out). Every name must exist (tests).</summary>
    internal static readonly HashSet<string> FloorNames = new()
    {
        "Sit-ups", "Crunches", "Overhead sit-ups", "V-ups",
        "Plank", "Long-lever plank", "Side plank (knees)", "Side plank", "Kneeling ab wheel rollouts",
        "Dead bugs", "Bent-knee leg lifts", "Lying leg raises", "Flutter kicks", "Arch body hold", "Prone leg lifts",
        "Cobra stretch", "Cat-cow", "Child's pose", "Knee-to-chest", "Glute bridge", "Bird dog",
        "Lying hamstring stretch", "Downward dog", "GMB wrist prep",
        "Knee push-ups", "Push-ups", "Decline push-ups",
        "Banded Nordic curl negatives", "Banded Nordic curls", "Nordic curl negatives", "Nordic curls",
    };

    /// <summary>Rep counts for moves that are done for reps but sit on no ladder (ladder moves get theirs from the
    /// ladder). Sized to fit the set at a slow pace. Every name must exist (tests).</summary>
    internal static readonly Dictionary<string, string> Aims = new()
    {
        ["Squat sky reaches"] = "8 slow reps",
        ["Reverse lunges"] = "6 per leg, alternating",
        ["Calf raises"] = "15 slow reps",
        ["Standing cross crunches"] = "10 per side, alternating",
        ["Dead bugs"] = "5 slow reps per side",
        ["Glute bridge"] = "8 slow reps",
        ["Cat-cow"] = "6 slow rounds",
        ["Standing back extension"] = "8 slow reps",
        ["Bird dog"] = "5 slow reps per side",
        ["Standing side bend"] = "5 slow reps per side",
        ["Good mornings"] = "8 slow reps",
        ["W-to-Y raises"] = "8 slow reps",
        ["Arm circles"] = "10 each way",
        ["Shoulder band warm-up"] = "5 of each move",
    };

    // ---------- the list ----------

    public static readonly Exercise[] All =
    {
        // ===== Warm-up: get the heart rate up =====
        Front("Jumping jacks",
            "Jump your feet out while your arms sweep overhead, then back together. Keep a light bounce. " +
            "Low-impact option: step one foot out at a time.",
            Category.Warmup,
            t => { var v = Wave(t, 1.1f);
                   return Pose.Standing with { LShoulder = 10 + 158 * v, RShoulder = 10 + 158 * v, LElbow = 10, RElbow = 10,
                                               LHip = 5 + 16 * v, RHip = 5 + 16 * v, LKnee = 5 - 5 * v, RKnee = 5 - 5 * v,
                                               Heel = 9 * MathF.Abs(Sine(t, 1.1f)) }; }, seconds: 45),

        Side("Chair dips",
            "Hands on the front edge of a stable chair or bench behind you (never one on wheels), fingers forward, knees bent " +
            "and feet flat. Bend your elbows straight back to lower your hips, then press back up. Shoulders down, away from your ears.",
            Category.Strength,
            (t, _) =>
            {
                float v = Rep(t, 1.3f, 0.2f, 1.1f, 0.4f);   // 0 = arms straight, 1 = bottom
                var hand = new PointF(-34, -60);
                var hip = new PointF(-22, Lerp(-62, -34, v));
                var ankle = new PointF(hip.X + 104, -4);
                var (th, sh) = SideFigure.Ik(hip, ankle, SideFigure.Thigh, SideFigure.Shin, 1);
                var (fth, fsh) = SideFigure.Ik(hip, new PointF(ankle.X - 3, ankle.Y), SideFigure.Thigh, SideFigure.Shin, 1);
                return new SidePose
                {
                    Fixed = true, X = hip.X, Y = hip.Y, Torso = 176,
                    NearThigh = th, NearShin = sh, NearFlex = -sh,
                    FarThigh = fth, FarShin = fsh, FarFlex = -fsh,
                    NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = -1,
                    Prop = Prop.ChairAtHands,
                };
            }, seconds: 45) with { Needs = Gear.Bench },

        Side("Pull-ups",
            "Hang from a bar with palms facing away, pull your chest up toward the bar, lower slowly. " +
            "Keep your ribs down and legs still; no swinging.",
            Category.Strength,
            (t, _) =>
            {
                float v = Rep(t, 1.2f, 0.3f, 1.6f, 0.4f);
                var hand = new PointF(8, -282);
                var shoulder = new PointF(hand.X - 6 - 6 * v, hand.Y + Lerp(80, 20, v));
                float torso = 182;
                var d = SideFigure.Dir(torso);
                var hip = new PointF(shoulder.X - d.X * SideFigure.HipToShoulder, shoulder.Y - d.Y * SideFigure.HipToShoulder);
                return new SidePose
                {
                    Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = 6 * v,
                    NearThigh = 14, NearShin = -40, FarThigh = 8, FarShin = -46,
                    NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = 1,
                    Prop = Prop.BarAtHands,
                };
            }, seconds: 45) with { Needs = Gear.PullUpBar },

        Front("Squats",
            "Feet shoulder-width, arms out for balance. Sit back like there's a chair behind you, then stand up and squeeze your glutes.",
            Category.Legs,
            t => { var v = Wave(t, 3.5f);
                   return Pose.Standing with { LHip = 12 + 45 * v, RHip = 12 + 45 * v, LKnee = 12 + 62 * v, RKnee = 12 + 62 * v,
                                               LShoulder = 8 + 72 * v, RShoulder = 8 + 72 * v }; }, seconds: 45),

        Side("Reverse lunges",
            "Hands on hips. Step one foot back and lower until both knees are bent about 90°, then push through the front heel " +
            "to stand. Alternate legs.",
            Category.Warmup,
            (t, _) =>
            {
                const float P = 3.4f;
                float v = Wave(t, P);
                var p = SidePose.Stand with
                {
                    NearThigh = Lerp(0, 72, v), NearShin = Lerp(0, -6, v),
                    FarThigh = Lerp(-3, -10, v), FarShin = Lerp(-3, -80, v), FarFlex = Lerp(0, 30, v),
                    ArmsRelative = true, NearArm = -40, NearFore = 30, FarArm = -44, FarFore = 26,
                    X = -10 - 25 * v,
                };
                return (int)(t / P) % 2 == 0 ? p : p.SwapSides();
            }, seconds: 45),

        Front("March in place",
            "Drive your knees up one at a time and swing your arms. Get your heart rate up a little.",
            Category.Warmup,
            t => March(t, 1.3f, 1f), seconds: 45),

        Front("Calf raises",
            "Hold the desk lightly. Rise onto your toes, pause, lower slowly. Pumps blood back up from your legs.",
            Category.Warmup,
            t => { var v = Wave(t, 2.2f);
                   return Pose.Standing with { Heel = 16 * v, LHip = 4, RHip = 4, LKnee = 4, RKnee = 4 }; }, seconds: 45),

        Front("Standing cross crunches",
            "Stand tall, hands lightly behind your head, elbows wide. Bring one knee up and across while you twist to touch " +
            "it with the opposite elbow, then switch. Brace your belly and keep it slow and controlled. Core work for the office.",
            Category.Core,
            t => { var s = Sine(t, 2.4f);
                   float l = MathF.Max(0, s), r = MathF.Max(0, -s);
                   return Pose.Standing with { LLift = l, RLift = r, LShoulder = 135, RShoulder = 135, LElbow = 120, RElbow = 120,
                                               Lean = 10 * (l - r) }; }, seconds: 45),

        // ===== Core =====
        Side("Sit-ups",
            "Lie on your back, knees bent, feet flat (tuck them under something if you need to). Fingertips by your temples, " +
            "don't pull on your neck. Curl up until you're sitting, then roll back down slowly.",
            Category.Core,
            (t, _) =>
            {
                float v = Rep(t, 1.2f, 0.2f, 1.6f, 0.4f);
                var hip = new PointF(-10, -8);
                var ankle = new PointF(hip.X + 84, -4);
                var (th, sh) = SideFigure.Ik(hip, ankle, SideFigure.Thigh, SideFigure.Shin, 1);
                var (fth, fsh) = SideFigure.Ik(hip, new PointF(ankle.X - 3, ankle.Y), SideFigure.Thigh, SideFigure.Shin, 1);
                return new SidePose
                {
                    Fixed = true, X = hip.X, Y = hip.Y,
                    Torso = Lerp(-92, -150, v), Chest = Lerp(0, -12, v), Head = Lerp(-24, -10, v),
                    NearThigh = th, NearShin = sh, NearFlex = -sh,
                    FarThigh = fth, FarShin = fsh, FarFlex = -fsh,
                    ArmsRelative = true, NearArm = 135, NearFore = -86, FarArm = 131, FarFore = -90,
                };
            }, seconds: 45),

        Side("Plank",
            "Forearms on the floor, elbows under your shoulders, body in one straight line from head to heels. " +
            "Squeeze your glutes and brace your belly like you're about to be poked. Don't let your hips sag.",
            Category.Core,
            (t, d) =>
            {
                float beta = 12 + 0.6f * Wave(t, 5f);
                var ankle = new PointF(-110, -8);
                var u = SideFigure.Dir(90 + beta);
                var hip = new PointF(ankle.X + u.X * 116, ankle.Y + u.Y * 116);
                var shoulder = new PointF(ankle.X + u.X * 196, ankle.Y + u.Y * 196);
                var hand = new PointF(shoulder.X + 38, -3);
                return new SidePose
                {
                    Fixed = true, X = hip.X, Y = hip.Y, Torso = 90 + beta, Head = -6,
                    NearThigh = beta - 90, NearShin = beta - 90, NearFlex = 40 - beta,
                    FarThigh = beta - 90, FarShin = beta - 90, FarFlex = 40 - beta,
                    NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = -1,
                };
            }, seconds: 45) with { Hold = true },

        Side("Dead bugs",
            "On your back, arms straight up, knees bent at 90° over your hips. Press your lower back into the floor and slowly " +
            "reach one arm overhead and the opposite leg out, then return. Alternate sides.",
            Category.Core,
            (t, _) =>
            {
                const float P = 4f;
                float v = Rep(t, 1.4f, 0.6f, 1.4f, 0.6f);
                var p = Supine with
                {
                    X = 20,
                    NearArm = Lerp(180, 255, v), NearFore = Lerp(180, 255, v), FarArm = 178, FarFore = 178,
                    NearThigh = 180, NearShin = 90, FarThigh = Lerp(178, 100, v), FarShin = Lerp(88, 100, v),
                };
                return (int)(t / P) % 2 == 0 ? p : p.SwapSides();
            }, seconds: 45),

        // ===== Lower back (القطنية) =====
        Side("Cobra stretch",
            "Lie face down, hands under your shoulders. Keep your hips on the floor and slowly press your chest up, " +
            "stretching the lower back. Hold a breath, lower down.",
            Category.LowerBack,
            (t, _) =>
            {
                float v = Rep(t, 2f, 2.5f, 2f, 1f);
                const float x = -10;
                return Prone with
                {
                    X = x, Torso = 90 + 22 * v, Chest = 32 * v, Head = Lerp(30, 10, v),
                    NearHand = new PointF(x + 64, 0), FarHand = new PointF(x + 61, 0), ElbowBend = -1,
                };
            }),

        Side("Cat-cow",
            "On hands and knees. Round your back up toward the ceiling and tuck your chin (cat), then let your belly drop " +
            "and lift your head (cow). Move slowly with your breath.",
            Category.LowerBack,
            (t, _) =>
            {
                float s = Sine(t, 7f), cat = MathF.Max(0, s), cow = MathF.Max(0, -s);
                return AllFours(-40) with
                {
                    Torso = 106 + 14 * cat - 8 * cow,
                    Chest = -24 * cat + 18 * cow,
                    Head = -28 * cat + 34 * cow,
                };
            }),

        Side("Child's pose",
            "Kneel, sit back on your heels and fold forward, arms stretched out in front. Let your lower back relax " +
            "and breathe into it.",
            Category.LowerBack,
            (t, _) =>
            {
                float v = Wave(t, 6f);
                const float x = -55;
                return new SidePose
                {
                    X = x, Torso = 80 + 3 * v, Chest = -2, Head = -4,
                    NearThigh = 50, NearShin = -90, NearFlex = -90,
                    FarThigh = 48, FarShin = -90, FarFlex = -90,
                    NearHand = new PointF(x + 160 + 6 * v, -2), FarHand = new PointF(x + 156 + 6 * v, -2), ElbowBend = -1,
                };
            }),

        Side("Knee-to-chest",
            "Lie on your back. Hug one knee into your chest and hold, keeping the other leg relaxed. " +
            "Switch legs halfway.",
            Category.LowerBack,
            (t, d) =>
            {
                float v = Hold(t, d);
                const float x = 30;
                float thigh = Lerp(90, 212, v);
                var knee = SideFigure.Along(new PointF(x, -6), thigh, SideFigure.Thigh);
                return Supine with
                {
                    X = x,
                    NearThigh = thigh, NearShin = Lerp(90, 118, v),
                    NearHand = new PointF(knee.X + 4, knee.Y + 4), FarHand = new PointF(knee.X + 2, knee.Y + 6), ElbowBend = -1,
                };
            }, seconds: 60, twoSided: true),

        Side("Glute bridge",
            "Lie on your back, knees bent, feet flat. Squeeze your glutes and lift your hips until your body is a straight " +
            "line from knees to shoulders. Lower slowly.",
            Category.LowerBack,
            (t, _) =>
            {
                float v = Rep(t, 1.3f, 1.2f, 1.5f, 0.5f);
                var sh = new PointF(-110, -6);
                float h = Lerp(7, 62, v);
                float dy = h - 6;
                var hip = new PointF(sh.X + MathF.Sqrt(SideFigure.HipToShoulder * SideFigure.HipToShoulder - dy * dy), -h);
                float torso = SideFigure.AngleOf(sh.X - hip.X, sh.Y - hip.Y);
                var ankle = new PointF(sh.X + 130, -4);
                var (th, shin) = SideFigure.Ik(hip, ankle, SideFigure.Thigh, SideFigure.Shin, 1);
                var (fth, fshin) = SideFigure.Ik(hip, new PointF(ankle.X - 3, ankle.Y), SideFigure.Thigh, SideFigure.Shin, 1);
                return new SidePose
                {
                    Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = -114 - torso,
                    NearThigh = th, NearShin = shin, NearFlex = -shin,
                    FarThigh = fth, FarShin = fshin, FarFlex = -fshin,
                    NearHand = new PointF(sh.X + 88, -2), FarHand = new PointF(sh.X + 85, -2),
                };
            }),

        Side("Standing back extension",
            "Stand tall with your hands on your lower back. Gently push your hips forward and lean back, looking up slightly. " +
            "Great antidote to sitting.",
            Category.LowerBack,
            (t, _) =>
            {
                float v = Rep(t, 1.6f, 2f, 1.6f, 0.8f);
                return SidePose.Stand with
                {
                    Torso = 180 + 22 * v, Chest = 8 * v, Head = 12 * v,
                    NearThigh = -6 * v, NearShin = -2 * v, FarThigh = -8 * v, FarShin = -4 * v,
                    ArmsRelative = true, NearArm = -40, NearFore = 26, FarArm = -44, FarFore = 22,
                };
            }),

        Side("Bird dog",
            "On hands and knees, reach one arm forward and the opposite leg back until both are level with your back. " +
            "Keep your hips square, hold, return. Switch sides halfway.",
            Category.LowerBack,
            (t, _) =>
            {
                float v = Rep(t, 1.4f, 2.2f, 1.4f, 0.6f);
                const float x = -40;
                var shoulder = new PointF(x + SideFigure.HipToShoulder * SideFigure.Dir(106).X,
                                          -58 + SideFigure.HipToShoulder * SideFigure.Dir(106).Y);
                var reach = SideFigure.Along(shoulder, 98, 86);
                var floor = new PointF(x + 77, 0);
                return AllFours(x) with
                {
                    NearHand = new PointF(Lerp(floor.X, reach.X, v), Lerp(floor.Y, reach.Y, v)),
                    FarThigh = Lerp(-2, -94, v), FarShin = Lerp(-90, -94, v),
                };
            }, seconds: 60, twoSided: true),

        Side("Prone leg lifts",
            "Floor version of the reverse hyperextension. Lie face down, arms by your sides. Squeeze your glutes and lift both " +
            "straight legs a few centimetres, hold a moment, lower slowly.",
            Category.LowerBack,
            (t, _) =>
            {
                float v = Rep(t, 1.2f, 1f, 1.4f, 0.6f);
                return Prone with
                {
                    X = 10, Head = 20,
                    NearThigh = Lerp(-90, -102, v), NearShin = Lerp(-90, -102, v),
                    FarThigh = Lerp(-90, -100, v), FarShin = Lerp(-90, -100, v),
                    NearArm = -88, NearFore = -88, FarArm = -90, FarFore = -90,
                };
            }),

        Front("Standing side bend",
            "Feet hip-width apart. Reach one arm overhead and lean the other way. Feel the stretch along your ribs and lower back.",
            Category.LowerBack,
            t => { var w = Sine(t, 6f); float l = MathF.Max(0, w), r = MathF.Max(0, -w);
                   return Pose.Standing with { Lean = 16 * w, LShoulder = 10 + 150 * l, RShoulder = 10 + 150 * r,
                                               LElbow = 25 * l, RElbow = 25 * r, LHip = 10, RHip = 10, LKnee = 10, RKnee = 10 }; }),

        // ===== Hamstrings (العضلة الخلفية) =====
        Side("Standing forward fold",
            "Feet hip-width, knees soft. Hinge at the hips and let your upper body hang toward your toes. " +
            "Hold, then roll up slowly one vertebra at a time.",
            Category.Hamstring,
            (t, _) =>
            {
                float v = Rep(t, 2.5f, 4f, 2.5f, 1f);
                float x = -10 - 22 * v;
                return SidePose.Stand with
                {
                    X = x, Torso = Lerp(180, 68, v), Chest = Lerp(0, -22, v), Head = Lerp(0, -10, v),
                    NearThigh = 12 * v, NearShin = 3 * v, FarThigh = 12 * v - 3, FarShin = 3 * v - 3,
                    NearHand = new PointF(x + 26, -4), FarHand = new PointF(x + 22, -4), ElbowBend = 1,
                };
            }),

        Side("Heel-up hamstring stretch",
            "Rest one heel on a stair step or another low, stable surface (not a chair on wheels), leg straight, toes up. Keep your back flat and lean forward from the hips " +
            "until you feel the back of the thigh. Switch legs halfway.",
            Category.Hamstring,
            (t, d) =>
            {
                float v = Hold(t, d);
                const float x = -55;
                var knee = SideFigure.Along(new PointF(x, -116), 62, SideFigure.Thigh);
                return SidePose.Stand with
                {
                    X = x, Torso = Lerp(178, 125, v), Head = -10 * v,
                    NearThigh = 62, NearShin = 62, NearFlex = 20, FarThigh = 0, FarShin = 0,
                    NearHand = new PointF(knee.X - 6, knee.Y - 4), FarHand = new PointF(knee.X - 9, knee.Y - 3), ElbowBend = -1,
                    Prop = Prop.ChairUnderFoot,
                };
            }, seconds: 60, twoSided: true),

        Side("Seated hamstring stretch",
            "Sit on the edge of your chair, one leg straight out with the heel on the floor and toes up. " +
            "Back straight, lean forward and slide your hands toward your knee. Switch legs halfway.",
            Category.Hamstring,
            (t, d) =>
            {
                float v = Hold(t, d);
                const float x = -30;
                var hip = new PointF(x, -58);
                var a = SideFigure.Along(hip, 60, 30);
                var b = SideFigure.Along(hip, 60, 82);
                var hand = new PointF(Lerp(a.X, b.X, v), Lerp(a.Y, b.Y, v) - 4);
                return SidePose.Stand with
                {
                    X = x, Torso = Lerp(178, 128, v), Head = -10 * v,
                    NearThigh = 60, NearShin = 60, NearFlex = 25,
                    FarThigh = 90, FarShin = 0, FarFlex = 0,
                    NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y + 2), ElbowBend = -1,
                    Prop = Prop.ChairUnderHip,
                };
            }, seconds: 60, twoSided: true),

        Side("Lying hamstring stretch",
            "Lie on your back, loop a towel or strap around one foot and raise that leg as straight as you can. " +
            "Keep the other leg on the floor. Switch legs halfway.",
            Category.Hamstring,
            (t, d) =>
            {
                float v = Hold(t, d);
                const float x = 20;
                float leg = Lerp(90, 172, v);
                var hip = new PointF(x, -6);
                var ankle = SideFigure.Along(hip, leg, SideFigure.Thigh + SideFigure.Shin);
                var sh = new PointF(hip.X - SideFigure.HipToShoulder, hip.Y);
                float dx = ankle.X - sh.X, dy = ankle.Y - sh.Y, len = MathF.Sqrt(dx * dx + dy * dy);
                float reach = MathF.Min(len - 20, 70);
                var hand = new PointF(sh.X + dx / len * reach, sh.Y + dy / len * reach);
                return Supine with
                {
                    X = x, NearThigh = leg, NearShin = leg,
                    NearHand = hand, FarHand = new PointF(hand.X - 2, hand.Y + 2), ElbowBend = -1,
                    Prop = Prop.StrapToFoot,
                };
            }, seconds: 60, twoSided: true),

        Side("Good mornings",
            "Hands behind your head, knees soft. Push your hips back and hinge forward with a flat back until you feel your " +
            "hamstrings, then drive the hips forward to stand.",
            Category.Hamstring,
            (t, _) =>
            {
                float v = Rep(t, 1.5f, 0.6f, 1.5f, 0.4f);
                return SidePose.Stand with
                {
                    X = -22 * v, Torso = Lerp(180, 100, v),
                    NearThigh = 14 * v, NearShin = 3 * v, FarThigh = 14 * v - 3, FarShin = 3 * v - 3,
                    ArmsRelative = true, NearArm = 135, NearFore = -86, FarArm = 131, FarFore = -90,
                };
            }),

        Side("Staggered-stance stretch",
            "Step one foot forward, heel down and toes up, back knee slightly bent. Hinge forward with a flat back, " +
            "hands on the back thigh. Switch legs halfway.",
            Category.Hamstring,
            (t, d) =>
            {
                float v = Hold(t, d);
                const float x = -10;
                return SidePose.Stand with
                {
                    X = x, Torso = Lerp(180, 122, v), Head = -8 * v,
                    NearThigh = 25, NearShin = 25, NearFlex = 30,
                    FarThigh = 0, FarShin = -35, FarFlex = 35,
                    NearHand = new PointF(x + 22, -62), FarHand = new PointF(x + 19, -60), ElbowBend = -1,
                };
            }, seconds: 60, twoSided: true),

        Side("Single-leg Romanian deadlift",
            "Stand on one leg, knee soft. Hinge at the hip and let the free leg swing back in line with your body until your " +
            "chest is near level, arms hanging. Keep your hips square, then stand back up. Switch legs halfway.",
            Category.Legs,
            (t, _) =>
            {
                float v = Rep(t, 1.8f, 0.8f, 1.8f, 0.6f);
                float torso = Lerp(180, 96, v);
                return SidePose.Stand with
                {
                    X = -22 * v, Torso = torso, Head = -8 * v,
                    NearThigh = Lerp(0, torso - 180, v), NearShin = Lerp(0, torso - 184, v), NearFlex = 10 * v,
                    FarThigh = 10 * v, FarShin = -2,
                    NearArm = Lerp(6, 2, v), NearFore = Lerp(14, 0, v), FarArm = Lerp(-6, -2, v), FarFore = Lerp(4, 0, v),
                };
            }, seconds: 60, twoSided: true),

        Side("Downward dog",
            "From hands and knees, lift your hips up and back into an upside-down V. Press your heels toward the floor and " +
            "pedal your feet, bending one knee then the other.",
            Category.Hamstring,
            (t, _) =>
            {
                float s = Sine(t, 3f), a = MathF.Max(0, s), b = MathF.Max(0, -s);
                return new SidePose
                {
                    X = -10, Torso = 56, NearArm = 56, NearFore = 56, FarArm = 54, FarFore = 54,
                    NearThigh = -35 + 18 * a, NearShin = -35 - 12 * a, NearFlex = 35 - 30 * a,
                    FarThigh = -36 + 18 * b, FarShin = -36 - 12 * b, FarFlex = 36 - 30 * b,
                };
            }),

        // ===== Mobility: shoulders & neck =====
        Front("Overhead reach",
            "Stand tall and sweep both arms overhead, rising onto your toes. Breathe in on the way up, out on the way down.",
            Category.Mobility,
            t => { var v = Wave(t, 4f);
                   return Pose.Standing with { LShoulder = 8 + 160 * v, RShoulder = 8 + 160 * v, Heel = 8 * v }; }),

        Front("Squat sky reaches",
            "Drop into a deep squat with your hands reaching down between your knees, then stand up and reach both arms " +
            "high overhead. Smooth and continuous.",
            Category.Warmup,
            t => { var s = Wave(t, 4f);   // 1 = bottom of the squat
                   return Pose.Standing with { LHip = 12 + 45 * s, RHip = 12 + 45 * s, LKnee = 12 + 62 * s, RKnee = 12 + 62 * s,
                                               LShoulder = Lerp(168, 20, s), RShoulder = Lerp(168, 20, s), Heel = 6 * (1 - s) }; }, seconds: 45),

        Front("Shoulder rolls",
            "Lift your shoulders up toward your ears, then roll them back and down. Big, slow circles.",
            Category.Mobility,
            t => { var v = Wave(t, 2.5f);
                   return Pose.Standing with { Shrug = 14 * v, LShoulder = 8 + 6 * v, RShoulder = 8 + 6 * v }; }),

        Front("W-to-Y raises",
            "Arms in a goal-post \"W\", squeeze your shoulder blades together, then press up into a \"Y\". Undoes the desk hunch.",
            Category.Mobility,
            t => { var v = Wave(t, 3f);
                   return Pose.Standing with { LShoulder = 85 + 65 * v, RShoulder = 85 + 65 * v, LElbow = 95 - 75 * v, RElbow = 95 - 75 * v }; }),

        Front("Neck side stretch",
            "Slowly tilt one ear toward your shoulder and hold for a breath, then switch. Gentle, never force it.",
            Category.Mobility,
            t => Pose.Standing with { HeadTilt = 28 * Sine(t, 6f) }),
    };

    public static Pose March(float t, float period, float intensity)
    {
        var s = Sine(t, period);
        float l = MathF.Max(0, s) * intensity, r = MathF.Max(0, -s) * intensity;
        return Pose.Standing with { LLift = l, RLift = r, LShoulder = 10 + 22 * r, RShoulder = 10 + 22 * l };
    }
}
