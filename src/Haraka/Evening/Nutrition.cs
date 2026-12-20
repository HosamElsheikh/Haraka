namespace Haraka;

/// <summary>A day's energy: what you burn, what to eat, what you ate. All estimates: the weekly trend is what counts.</summary>
public sealed record EnergyDay(int Bmr, int Burn, int Target, int Eaten, int ProteinTarget, int Protein, int ActiveKcal)
{
    public int Left => Target - Eaten;
}

/// <summary>
/// Calories and protein from your age, height, weight and goal:
/// <list type="bullet">
/// <item>Resting burn (BMR): Mifflin-St Jeor, the most accurate of the simple formulas.</item>
/// <item>A desk day on top of that: BMR × 1.25 (sitting, a little walking around the house).</item>
/// <item>Plus what you actually do: Haraka's exercise breaks and walks, the gym and football (MET values; the resting
/// part is already in the 1.25, so each counts MET − 1).</item>
/// <item>Losing fat: eat 20% under that, never more than 500 kcal under (about 0.5 kg a week), and never below a floor
/// (1,500 kcal for men, 1,200 for women). Gaining: 250 over.</item>
/// <item>Protein: 1.8 g per kg to keep (and build) muscle while losing fat.</item>
/// </list>
/// A gym or football session counts once you say it's done, or while it's still planned for today (so dinner on a
/// football night already has the extra); a skipped one doesn't.
/// </summary>
public static class Nutrition
{
    public static bool Known(EveningSettings e) => e.Age > 0 && e.HeightCm > 0 && e.WeightKg > 0;

    public static int Bmr(EveningSettings e) => (int)Math.Round(10 * e.WeightKg + 6.25 * e.HeightCm - 5 * e.Age + (e.Sex == "Female" ? -161 : 5));

    static double Kcal(double met, double kg, double minutes) => (met - 1) * kg * minutes / 60;

    /// <summary>Active calories today: exercise breaks, walks, gym and football (planned or done, not skipped).</summary>
    public static int Active(EveningSettings e, DayRecord rec, DayPlan? plan)
    {
        double kg = e.WeightKg;
        double kcal = Kcal(4.5, kg, rec.ExerciseSeconds / 60.0) + Kcal(3.5, kg, rec.Walks * 15);
        bool gym = rec.Gym == "done" || (rec.Gym == "" && plan?.Has(BlockKind.Gym) == true);
        bool football = rec.Football == "done" || (rec.Football == "" && plan?.Has(BlockKind.Football) == true);
        if (gym) kcal += Kcal(5, kg, e.GymLength);
        if (football) kcal += Kcal(7, kg, e.FootballLength * 0.8);   // about 80% of the time actually playing
        return (int)Math.Round(kcal);
    }

    public static EnergyDay Day(EveningSettings e, DayRecord rec, DayPlan? plan)
    {
        int eaten = rec.Food.Sum(f => f.Kcal), protein = rec.Food.Sum(f => f.Protein);
        if (!Known(e)) return new EnergyDay(0, 0, 0, eaten, 0, protein, 0);
        int bmr = Bmr(e), active = Active(e, rec, plan);
        int burn = (int)Math.Round(bmr * 1.25) + active;
        int floor = e.Sex == "Female" ? 1200 : 1500;
        int target = e.Goal switch
        {
            "Gain" => burn + 250,
            "Maintain" => burn,
            _ => Math.Max(floor, burn - Math.Min(500, (int)Math.Round(burn * 0.2))),
        };
        int proteinTarget = (int)Math.Min(220, Math.Round(1.8 * e.WeightKg / 5) * 5);
        return new EnergyDay(bmr, burn, (int)Math.Round(target / 10.0) * 10, eaten, proteinTarget, protein, active);
    }

    /// <summary>
    /// Everyday food in Egypt, one usual portion each, so logging is one click. Calories and protein are typical
    /// values: close enough for a daily total, not a lab result.
    /// </summary>
    public static readonly (string Name, int Kcal, int Protein)[] Presets =
    {
        ("Foul sandwich", 300, 12),
        ("Ta'ameya sandwich", 350, 10),
        ("Koshary, medium", 700, 20),
        ("Grilled chicken breast, 200 g", 330, 62),
        ("Kofta, 4 pieces", 400, 28),
        ("Rice, 1 cup", 200, 4),
        ("Baladi bread, 1 loaf", 250, 9),
        ("2 eggs", 150, 12),
        ("Tuna, 1 can", 200, 40),
        ("Greek yogurt or rayeb, 1 cup", 150, 15),
        ("Whey protein, 1 scoop", 120, 24),
        ("Pasta plate (macarona bechamel)", 600, 22),
        ("Mahshi plate", 450, 10),
        ("Shawarma sandwich", 550, 30),
        ("Pizza, 1 slice", 285, 12),
        ("Salad bowl", 80, 3),
        ("Banana", 105, 1),
        ("Apple", 95, 0),
        ("Dates, 3", 200, 2),
        ("Tea with 2 sugars", 35, 0),
        ("Fresh juice, 1 glass", 150, 1),
        ("Soft drink, 1 can", 140, 0),
    };
}
