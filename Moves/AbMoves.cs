namespace Haraka;

/// <summary>Sit-up progression (crunch → sit-up → overhead sit-up → V-up) and leg-raise progression.</summary>
public static class AbMoves
{
    // ---------- lying on the back, knees bent, feet flat (sit-up family) ----------

    static SidePose KneesBent(float torso, float chest, float head)
    {
        var hip = new PointF(-10, -8);
        var ankle = new PointF(hip.X + 84, -4);
        var (th, sh) = SideFigure.Ik(hip, ankle, SideFigure.Thigh, SideFigure.Shin, 1);
        var (fth, fsh) = SideFigure.Ik(hip, new PointF(ankle.X - 3, ankle.Y), SideFigure.Thigh, SideFigure.Shin, 1);
        return new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Chest = chest, Head = head,
            NearThigh = th, NearShin = sh, NearFlex = -sh,
            FarThigh = fth, FarShin = fsh, FarFlex = -fsh,
        };
    }

    public static readonly Exercise Crunches = Exercises.Side("Crunches",
        "Lie on your back, knees bent, feet flat. Fingertips by your temples, elbows wide. Curl your ribs toward your hips so only " +
        "your shoulder blades leave the floor, pause, and lower slowly. Keep your chin off your chest and don't pull on your neck.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.0f, 0.4f, 1.4f, 0.4f);
            return KneesBent(Exercises.Lerp(-92, -112, v), Exercises.Lerp(0, -28, v), Exercises.Lerp(-24, -14, v)) with
            {
                ArmsRelative = true, NearArm = 135, NearFore = -86, FarArm = 131, FarFore = -90,
            };
        }, seconds: 45);

    public static readonly Exercise OverheadSitUps = Exercises.Side("Overhead sit-ups",
        "Lie on your back, knees bent, feet flat (hook them under something if you need to), arms stretched overhead. Swing your " +
        "arms up as you curl all the way to sitting and reach toward your toes, then roll back down slowly, one vertebra at a time. " +
        "The long reach makes it harder than a normal sit-up.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.3f, 0.3f, 1.8f, 0.4f);
            float arms = Exercises.Lerp(-92, -268, Exercises.Smooth(v));   // overhead on the floor → up → forward
            return KneesBent(Exercises.Lerp(-92, -158, v), Exercises.Lerp(0, -8, v), Exercises.Lerp(-24, -6, v)) with
            {
                NearArm = arms, NearFore = arms, FarArm = arms + 3, FarFore = arms + 3,
            };
        }, seconds: 45);

    public static readonly Exercise VUps = Exercises.Side("V-ups",
        "Lie flat with your arms stretched overhead and legs straight. Together, lift your straight legs and your upper body " +
        "and reach toward your shins, so you balance on your tailbone in a \"V\". Lower slowly without letting your legs or shoulders touch down. " +
        "Bend your knees a little if you need to.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.4f, 0.5f, 1.8f, 0.5f);
            var hip = new PointF(-10, -8 - 8 * v);
            float leg = Exercises.Lerp(96, 136, v);
            float arms = Exercises.Lerp(-92, -258, Exercises.Smooth(v));
            return new SidePose
            {
                Fixed = true, X = hip.X, Y = hip.Y,
                Torso = Exercises.Lerp(-92, -138, v), Head = Exercises.Lerp(-24, -6, v),
                NearThigh = leg, NearShin = leg, NearFlex = 20,
                FarThigh = leg - 2, FarShin = leg - 2, FarFlex = 20,
                NearArm = arms, NearFore = arms, FarArm = arms + 3, FarFore = arms + 3,
            };
        }, seconds: 45);

    // ---------- leg raises ----------

    public static readonly Exercise BentKneeLegLifts = Exercises.Side("Bent-knee leg lifts",
        "Lie on your back, hands flat by your hips, lower back pressed into the floor. With your knees bent, draw them up toward " +
        "your chest, then lower your feet back down slowly, stopping just above the floor. Keep your lower back from arching.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.3f, 0.3f, 1.8f, 0.4f);
            float thigh = Exercises.Lerp(112, 168, v), shin = Exercises.Lerp(70, 118, v);
            return Exercises.Supine with
            {
                X = 15, NearThigh = thigh, NearShin = shin, FarThigh = thigh - 3, FarShin = shin - 3,
                NearArm = 88, NearFore = 88, FarArm = 90, FarFore = 90,
            };
        }, seconds: 45);

    public static readonly Exercise LyingLegRaises = Exercises.Side("Lying leg raises",
        "Lie on your back, legs straight and together, hands flat by your hips (or under your tailbone). Keeping your lower back " +
        "pressed down, raise your legs to vertical, then lower them slowly, stopping just above the floor. Bend your knees if your back arches.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.5f, 0.3f, 2.0f, 0.4f);
            float leg = Exercises.Lerp(98, 176, v);
            return Exercises.Supine with
            {
                X = 15, NearThigh = leg, NearShin = leg, NearFlex = 15, FarThigh = leg - 2, FarShin = leg - 2, FarFlex = 15,
                NearArm = 88, NearFore = 88, FarArm = 90, FarFore = 90,
            };
        }, seconds: 45);

    public static readonly Exercise FlutterKicks = Exercises.Side("Flutter kicks",
        "Lie on your back, hands under your hips, lower back pressed down, shoulders lifted a little. With straight legs hovering " +
        "just above the floor, make small, quick up-and-down scissor kicks. Breathe steadily and keep your belly braced.",
        Category.Core,
        (t, _) =>
        {
            float s = Exercises.Sine(t, 0.9f);
            float a = 112 + 16 * s, b = 112 - 16 * s;
            return Exercises.Supine with
            {
                X = 15, Torso = -97, Chest = -8, Head = -30,
                NearThigh = a, NearShin = a, NearFlex = 15, FarThigh = b, FarShin = b, FarFlex = 15,
                NearArm = 88, NearFore = 88, FarArm = 90, FarFore = 90,
            };
        }, seconds: 45) with { Hold = true };

    /// <summary>Hanging from a bar, arms straight; the legs are the only thing that moves.</summary>
    static SidePose Hanging(float thigh, float shin, float tilt)
    {
        var hand = new PointF(8, -282);
        var shoulder = new PointF(hand.X - 6, hand.Y + 80);
        float torso = 182 + tilt;
        var d = SideFigure.Dir(torso);
        var hip = new PointF(shoulder.X - d.X * SideFigure.HipToShoulder, shoulder.Y - d.Y * SideFigure.HipToShoulder);
        return new SidePose
        {
            Fixed = true, X = hip.X, Y = hip.Y, Torso = torso, Head = 4,
            NearThigh = thigh, NearShin = shin, FarThigh = thigh - 2, FarShin = shin - 2,
            NearHand = hand, FarHand = new PointF(hand.X - 3, hand.Y), ElbowBend = 1,
            Prop = Prop.BarAtHands,
        };
    }

    public static readonly Exercise HangingKneeRaises = Exercises.Side("Hanging knee raises",
        "Hang from a bar with your shoulders pulled down away from your ears. Without swinging, draw your knees up toward your " +
        "chest by curling your pelvis, then lower slowly to a full hang.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.4f, 0.4f, 1.8f, 0.5f);
            return Hanging(Exercises.Lerp(2, 108, v), Exercises.Lerp(2, 8, v), tilt: -8 * v);
        }, seconds: 45) with { Needs = Gear.PullUpBar };

    public static readonly Exercise HangingLegRaises = Exercises.Side("Hanging leg raises",
        "Hang from a bar, shoulders pulled down. Keeping your legs straight, raise them in front of you as high as you can without " +
        "swinging, then lower them slowly. Bend your knees if you can't keep them straight.",
        Category.Core,
        (t, _) =>
        {
            float v = Exercises.Rep(t, 1.6f, 0.4f, 2.0f, 0.5f);
            float leg = Exercises.Lerp(2, 86, v);
            return Hanging(leg, leg, tilt: -6 * v);
        }, seconds: 45) with { Needs = Gear.PullUpBar };
}
