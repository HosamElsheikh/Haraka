namespace Haraka;

/// <summary>Equipment an exercise needs. Exercises whose gear you don't have are skipped (ladders step around them).</summary>
[Flags]
public enum Gear
{
    None = 0,
    Band = 1 << 0,        // resistance band (loop or tube) + door anchor
    PullUpBar = 1 << 1,   // doorway or mounted pull-up bar
    DipBars = 1 << 2,     // dip station / parallettes / two chairs that cannot roll or tip
    Bench = 1 << 3,       // one stable chair, bench, sofa or step that won't roll (Bulgarian split squats, chair dips)
    AbWheel = 1 << 4,     // ab roller
    FootAnchor = 1 << 5,  // something solid to hook your heels under (heavy sofa/bed, Nordic strap)
    Table = 1 << 6,       // a sturdy table or high bench you can lie over (reverse hyperextensions)
    Floor = 1 << 7,       // room to lie, kneel or put your hands on the floor: always there except in office mode (not in My equipment)
}

public static class GearInfo
{
    /// <summary>What appears in the tray menu → My equipment, in suggested buying order (see README → Equipment plan).</summary>
    public static readonly (Gear Gear, string Name, string Unlocks)[] Items =
    {
        (Gear.Band, "Resistance band (+ door anchor)", "the shoulder band warm-up, Pallof press, banded Nordic curls"),
        (Gear.PullUpBar, "Doorway pull-up bar", "scapular pulls, arch hangs, pull-up negatives, pull-ups"),
        (Gear.FootAnchor, "Nordic curl strap (or a heavy sofa to hook your heels under)", "Nordic curl negatives and Nordic curls"),
        (Gear.DipBars, "Dip bars / tall parallettes", "support holds, negative dips, dips"),
        (Gear.AbWheel, "Ab wheel", "kneeling ab wheel rollouts"),
        (Gear.Bench, "Stable chair, bench or step (won't roll)", "Bulgarian split squats, chair dips"),
        (Gear.Table, "Sturdy table or high bench", "reverse hyperextensions"),
    };

    /// <summary>"resistance band (+ door anchor) + doorway pull-up bar", in the interface language.</summary>
    public static string Describe(Gear g) =>
        g == Gear.None ? L.T("no equipment")
        : string.Join(" + ", Items.Where(i => g.HasFlag(i.Gear)).Select(i => L.Rtl ? L.T(i.Name) : i.Name.ToLowerInvariant()));
}
