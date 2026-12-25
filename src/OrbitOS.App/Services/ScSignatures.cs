namespace OrbitOS.App.Services;

/// <summary>
/// What a radar signature (the RS number on the scanner) can be. Every rock of an ore, and every salvageable panel,
/// has a fixed signature and a cluster shows the sum, so the number divides back into what and how many.
/// Pure logic over a community table: neither telemetry nor Game.log reports signatures.
/// </summary>
/// <remarks>
/// Ore values: the tables scminer.rocks (marked 5.0), grimhex.net and starvein.app agree on, read December 2026. Panel and
/// debris values: github.com/Diftic/SC_Signature_Scanner, extracted from the 4.7 game files. The game can change
/// them in any patch.
/// </remarks>
public static class ScSignatures
{
    /// <summary>The largest cluster of ship-mineable rocks considered.</summary>
    internal const int MaxRocks = 10;

    /// <summary>The largest cluster of ground deposits considered.</summary>
    internal const int MaxDeposits = 20;

    private const int Panel = 2000, HandDeposit = 3000, GroundDeposit = 4000;

    /// <summary>Ship-mineable ores and the signature of one rock.</summary>
    internal static readonly IReadOnlyList<(string Ore, int Signature)> Ores =
    [
        ("Quantainium", 3170), ("Stileron", 3185), ("Savrilium", 3200), ("Ouratite", 3370), ("Riccite", 3385),
        ("Lindinium", 3400), ("Beryl", 3540), ("Taranite", 3555), ("Borase", 3570), ("Gold", 3585), ("Bexalite", 3600),
        ("Laranite", 3825), ("Aslarite", 3840), ("Titanium", 3855), ("Tungsten", 3870), ("Agricium", 3885), ("Torite", 3900),
        ("Hephaestanite", 4180), ("Tin", 4195), ("Quartz", 4210), ("Corundum", 4225), ("Copper", 4240), ("Silicon", 4255),
        ("Iron", 4270), ("Aluminum", 4285), ("Ice", 4300),
    ];

    private static readonly (string Name, int Signature)[] Debris =
        [("Small wreck debris", 1700), ("Medium wreck debris", 1850), ("Large wreck debris", 2400), ("Capital wreck debris", 3000)];

    /// <summary>The number in what the player typed ("12,680", "12 680 RS"); null when there is none.</summary>
    internal static int? Parse(string? text)
    {
        var digits = new string((text ?? "").Where(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var n) && n > 0 ? n : null;
    }

    /// <summary>What a rock signature can be, fewest rocks first. Empty when no single ore fits.</summary>
    public static IReadOnlyList<string> Rocks(int signature)
    {
        var found = Ores.Where(o => Fits(signature, o.Signature, MaxRocks))
            .Select(o => (Count: signature / o.Signature, Text: $"{o.Ore} × {signature / o.Signature}")).ToList();
        if (Fits(signature, HandDeposit, MaxDeposits)) found.Add((signature / HandDeposit, $"Hand-mining deposit × {signature / HandDeposit}"));
        if (Fits(signature, GroundDeposit, MaxDeposits)) found.Add((signature / GroundDeposit, $"Ground-vehicle deposit × {signature / GroundDeposit}"));
        return found.OrderBy(f => f.Count).Select(f => f.Text).ToList();
    }

    /// <summary>What a wreck signature can be. Empty when nothing fits.</summary>
    public static IReadOnlyList<string> Wrecks(int signature)
    {
        var found = Debris.Where(d => d.Signature == signature).Select(d => d.Name).ToList();
        if (signature % Panel == 0) found.Insert(0, $"Salvageable panels × {signature / Panel}");
        return found;
    }

    private static bool Fits(int signature, int one, int max) => signature > 0 && signature % one == 0 && signature / one <= max;
}
