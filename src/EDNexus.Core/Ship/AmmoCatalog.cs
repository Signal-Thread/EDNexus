namespace EDNexus.Core.Ship;

/// <summary>
/// How much ammunition a full stock module holds, and what to call it. The journal's <c>Loadout</c> reports what
/// is left but not what a full load is, so judging "low" needs this table. Values are transcribed from the
/// community <c>coriolis-data</c> reference, like <see cref="ModulePowerCatalog"/>. Engineered modules report
/// their own <c>AmmoClipSize</c> / <c>AmmoMaximum</c> modifiers, which override these numbers.
/// </summary>
public static class AmmoCatalog
{
    /// <summary>A full load: rounds in the clip and in reserve.</summary>
    public readonly record struct Capacity(int Clip, int Hopper);

    // "symbol|clip|hopper"
    private static readonly string[] Rows =
    {
        "hpt_advancedtorppylon_fixed_large|4|4",
        "hpt_advancedtorppylon_fixed_medium|1|2",
        "hpt_advancedtorppylon_fixed_small|1|1",
        "hpt_atdumbfiremissile_fixed_large|12|128",
        "hpt_atdumbfiremissile_fixed_large_v2|12|128",
        "hpt_atdumbfiremissile_fixed_medium|8|64",
        "hpt_atdumbfiremissile_fixed_medium_v2|8|64",
        "hpt_atdumbfiremissile_turret_large|12|128",
        "hpt_atdumbfiremissile_turret_large_v2|12|128",
        "hpt_atdumbfiremissile_turret_medium|8|64",
        "hpt_atdumbfiremissile_turret_medium_v2|8|64",
        "hpt_atmulticannon_fixed_large|100|2100",
        "hpt_atmulticannon_fixed_large_v2|100|2100",
        "hpt_atmulticannon_fixed_medium|100|2100",
        "hpt_atmulticannon_fixed_medium_v2|100|2100",
        "hpt_atmulticannon_gimbal_large|100|2100",
        "hpt_atmulticannon_gimbal_medium|100|2100",
        "hpt_atmulticannon_turret_large|90|2100",
        "hpt_atmulticannon_turret_large_v2|90|2100",
        "hpt_atmulticannon_turret_medium|90|2100",
        "hpt_atmulticannon_turret_medium_v2|90|2100",
        "hpt_atventdisruptorpylon_fixed_large|1|125",
        "hpt_atventdisruptorpylon_fixed_medium|1|64",
        "hpt_basicmissilerack_fixed_large|6|36",
        "hpt_basicmissilerack_fixed_medium|6|18",
        "hpt_basicmissilerack_fixed_small|6|6",
        "hpt_cannon_fixed_huge|6|120",
        "hpt_cannon_fixed_large|6|120",
        "hpt_cannon_fixed_medium|6|120",
        "hpt_cannon_fixed_small|6|120",
        "hpt_cannon_gimbal_huge|5|100",
        "hpt_cannon_gimbal_large|5|100",
        "hpt_cannon_gimbal_medium|5|100",
        "hpt_cannon_gimbal_medium_burst|9|300",
        "hpt_cannon_gimbal_small|5|100",
        "hpt_cannon_turret_large|5|100",
        "hpt_cannon_turret_medium|5|100",
        "hpt_cannon_turret_small|5|100",
        "hpt_causticmissile_fixed_medium|7|40",
        "hpt_causticsinklauncher_turret_tiny|1|5",
        "hpt_chafflauncher_tiny|1|10",
        "hpt_drunkmissilerack_fixed_medium|12|120",
        "hpt_dumbfiremissilerack_fixed_large|12|96",
        "hpt_dumbfiremissilerack_fixed_medium|12|48",
        "hpt_dumbfiremissilerack_fixed_medium_advanced|12|64",
        "hpt_dumbfiremissilerack_fixed_medium_lasso|12|48",
        "hpt_dumbfiremissilerack_fixed_small|8|16",
        "hpt_dumbfiremissilerack_fixed_small_advanced|8|64",
        "hpt_flakmortar_fixed_medium|1|32",
        "hpt_flakmortar_turret_medium|1|32",
        "hpt_flechettelauncher_fixed_medium|1|72",
        "hpt_flechettelauncher_turret_medium|1|72",
        "hpt_guardian_gausscannon_fixed_medium|1|80",
        "hpt_guardian_gausscannon_fixed_small|1|80",
        "hpt_guardian_plasmalauncher_fixed_large|15|200",
        "hpt_guardian_plasmalauncher_fixed_medium|15|200",
        "hpt_guardian_plasmalauncher_fixed_small|15|200",
        "hpt_guardian_plasmalauncher_turret_large|15|200",
        "hpt_guardian_plasmalauncher_turret_medium|15|200",
        "hpt_guardian_plasmalauncher_turret_small|15|200",
        "hpt_guardian_shardcannon_fixed_large|5|180",
        "hpt_guardian_shardcannon_fixed_medium|5|180",
        "hpt_guardian_shardcannon_fixed_small|5|180",
        "hpt_guardian_shardcannon_turret_large|5|180",
        "hpt_guardian_shardcannon_turret_medium|5|180",
        "hpt_guardian_shardcannon_turret_small|5|180",
        "hpt_heatsinklauncher_turret_tiny|1|3",
        "hpt_human_extraction_fixed_medium|1|96",
        "hpt_minelauncher_fixed_medium|3|72",
        "hpt_minelauncher_fixed_small|1|36",
        "hpt_minelauncher_fixed_small_impulse|1|36",
        "hpt_mining_seismchrgwarhd_fixed_medium|1|72",
        "hpt_mining_seismchrgwarhd_turret_medium|1|72",
        "hpt_mining_subsurfdispmisle_fixed_medium|1|96",
        "hpt_mining_subsurfdispmisle_fixed_small|1|32",
        "hpt_mining_subsurfdispmisle_turret_medium|1|96",
        "hpt_mining_subsurfdispmisle_turret_small|1|32",
        "hpt_mkiiplasmashockautocannon_fixed_large|18|0",
        "hpt_multicannon_fixed_huge|100|2100",
        "hpt_multicannon_fixed_large|100|2100",
        "hpt_multicannon_fixed_medium|100|2100",
        "hpt_multicannon_fixed_medium_advanced|100|2100",
        "hpt_multicannon_fixed_small|100|2100",
        "hpt_multicannon_fixed_small_advanced|100|2100",
        "hpt_multicannon_fixed_small_strong|60|1000",
        "hpt_multicannon_gimbal_huge|90|2100",
        "hpt_multicannon_gimbal_large|90|2100",
        "hpt_multicannon_gimbal_medium|90|2100",
        "hpt_multicannon_gimbal_small|90|2100",
        "hpt_multicannon_turret_large|90|2100",
        "hpt_multicannon_turret_medium|90|2100",
        "hpt_multicannon_turret_small|90|2100",
        "hpt_plasmaaccelerator_fixed_huge|5|100",
        "hpt_plasmaaccelerator_fixed_large|5|100",
        "hpt_plasmaaccelerator_fixed_large_advanced|20|300",
        "hpt_plasmaaccelerator_fixed_medium|5|100",
        "hpt_plasmapointdefence_turret_tiny|12|10000",
        "hpt_plasmashockcannon_fixed_large|16|880",
        "hpt_plasmashockcannon_fixed_medium|16|880",
        "hpt_plasmashockcannon_fixed_small|16|880",
        "hpt_plasmashockcannon_gimbal_large|16|880",
        "hpt_plasmashockcannon_gimbal_medium|16|880",
        "hpt_plasmashockcannon_gimbal_small|16|880",
        "hpt_plasmashockcannon_turret_large|16|880",
        "hpt_plasmashockcannon_turret_medium|16|880",
        "hpt_plasmashockcannon_turret_small|16|880",
        "hpt_railgun_fixed_medium|1|80",
        "hpt_railgun_fixed_medium_burst|3|240",
        "hpt_railgun_fixed_small|1|80",
        "hpt_slugshot_fixed_large|3|180",
        "hpt_slugshot_fixed_large_range|3|180",
        "hpt_slugshot_fixed_medium|3|180",
        "hpt_slugshot_fixed_small|3|180",
        "hpt_slugshot_gimbal_large|3|180",
        "hpt_slugshot_gimbal_medium|3|180",
        "hpt_slugshot_gimbal_small|3|180",
        "hpt_slugshot_turret_large|3|180",
        "hpt_slugshot_turret_medium|3|180",
        "hpt_slugshot_turret_small|3|180",
    };

    // Symbol prefix (after "hpt_") to the name used on screen and in callouts.
    private static readonly (string Prefix, string Name)[] Names =
    {
        ("dumbfiremissilerack", "missiles"),
        ("basicmissilerack", "seeker missiles"),
        ("drunkmissilerack", "pack-hound missiles"),
        ("causticmissile", "enzyme missiles"),
        ("atdumbfiremissile", "AX missiles"),
        ("atventdisruptorpylon", "nanite torpedoes"),
        ("advancedtorppylon", "torpedoes"),
        ("minelauncher", "mines"),
        ("atmulticannon", "AX multi-cannons"),
        ("multicannon", "multi-cannons"),
        ("cannon", "cannons"),
        ("slugshot", "fragment cannons"),
        ("railgun", "rail guns"),
        ("plasmaaccelerator", "plasma accelerators"),
        ("plasmashockcannon", "shock cannons"),
        ("mkiiplasmashockautocannon", "shock autocannons"),
        ("flakmortar", "flak launchers"),
        ("flechettelauncher", "flechette launchers"),
        ("guardian_gausscannon", "gauss cannons"),
        ("guardian_plasmalauncher", "plasma chargers"),
        ("guardian_shardcannon", "shard cannons"),
        ("mining_seismchrgwarhd", "seismic charges"),
        ("mining_subsurfdispmisle", "displacement missiles"),
        ("human_extraction", "displacement missiles"),
        ("chafflauncher", "chaff"),
        ("heatsinklauncher", "heat sinks"),
        ("causticsinklauncher", "caustic sinks"),
        ("plasmapointdefence", "point defence"),
    };

    private static readonly Lazy<Dictionary<string, Capacity>> Table = new(() =>
    {
        var map = new Dictionary<string, Capacity>(Rows.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
        {
            var p = row.Split('|');
            map[p[0]] = new Capacity(
                int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture));
        }
        return map;
    });

    /// <summary>A full stock load for a module symbol, or null if it isn't in the table.</summary>
    public static Capacity? Lookup(string symbol) => Table.Value.TryGetValue(symbol, out var c) ? c : null;

    /// <summary>The plural name for a weapon's ammunition, or "other weapons" for one we don't know.</summary>
    public static string NameOf(string symbol)
    {
        foreach (var (prefix, name) in Names)
            if (symbol.StartsWith("hpt_" + prefix, StringComparison.OrdinalIgnoreCase)) return name;
        return "other weapons";
    }
}
