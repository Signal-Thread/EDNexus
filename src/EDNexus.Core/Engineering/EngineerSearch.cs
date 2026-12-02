using System.Text.RegularExpressions;

namespace EDNexus.Core.Engineering;

/// <summary>An engineer found by <see cref="EngineerSearch"/>, with the modules the query matched.</summary>
/// <param name="Modules">Matched modules and this engineer's max grade for each; empty when the name or system matched.</param>
public sealed record EngineerMatch(EngineerStanding Standing, IReadOnlyList<(string Module, int Grade)> Modules);

/// <summary>
/// "Who can do this for me?" — filters engineer standings by a free-text query: a module ("thrusters",
/// "fsd"), a blueprint ("dirty drives"), an engineer or system name, optionally with a minimum grade
/// ("g5 thrusters"). Unlocked engineers lead, then the highest grade on offer.
/// </summary>
public static partial class EngineerSearch
{
    // Exact-module shorthands commanders type. Matched only as the whole query, so "fsd" means the
    // drive and not the interdictor.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fsd"] = "Frame Shift Drive",
        ["fsdi"] = "Frame Shift Drive Interdictor",
        ["pd"] = "Power Distributor",
        ["pp"] = "Power Plant",
        ["hrp"] = "Hull Reinforcement",
        ["mc"] = "Multi-cannon",
        ["afm"] = "Auto Field-Maintenance Unit",
        ["afmu"] = "Auto Field-Maintenance Unit",
        ["dss"] = "Detailed Surface Scanner",
        ["ecm"] = "Electronic Countermeasure",
        ["scb"] = "Shield Cell Bank",
        ["sg"] = "Shield Generator",
        ["sb"] = "Shield Booster",
        ["kws"] = "Kill Warrant Scanner",
    };

    [GeneratedRegex(@"^g([1-5])$", RegexOptions.IgnoreCase)]
    private static partial Regex GradeToken();

    public static IReadOnlyList<EngineerMatch> Find(
        IReadOnlyList<EngineerStanding> standings, string? query, EngineeringCatalog? catalog = null)
    {
        var tokens = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var minGrade = 0;
        var words = new List<string>();
        foreach (var t in tokens)
        {
            var g = GradeToken().Match(t);
            if (g.Success) minGrade = int.Parse(g.Groups[1].Value);
            else words.Add(t.ToLowerInvariant());
        }

        if (words.Count == 0 && minGrade == 0)
            return standings.Select(s => new EngineerMatch(s, Array.Empty<(string, int)>())).ToList();

        var cat = catalog ?? EngineeringCatalog.Default;
        var phrase = string.Join(' ', words);
        var blueprintModules = cat.Blueprints
            .Where(b => words.Count > 0 && AllWordsIn(words, b.Name + " " + b.Module))
            .Select(b => b.Module)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool ModuleMatches(string module)
            => words.Count == 0
               || (Aliases.TryGetValue(phrase, out var exact)
                   ? string.Equals(module, exact, StringComparison.OrdinalIgnoreCase)
                   : AllWordsIn(words, module) || blueprintModules.Contains(module));

        var results = new List<(EngineerMatch Match, int Index)>();
        for (var i = 0; i < standings.Count; i++)
        {
            var e = standings[i].Engineer;
            var modules = e.Modules
                .Where(m => m.Value >= Math.Max(1, minGrade) && ModuleMatches(m.Key))
                .OrderByDescending(m => m.Value).ThenBy(m => m.Key)
                .Select(m => (m.Key, m.Value))
                .ToList();

            if (modules.Count > 0)
                results.Add((new EngineerMatch(standings[i], modules), i));
            else if (minGrade == 0 && words.Count > 0 && (AllWordsIn(words, e.Name) || AllWordsIn(words, e.System)))
                results.Add((new EngineerMatch(standings[i], Array.Empty<(string, int)>()), i));
        }

        return results
            .OrderByDescending(r => r.Match.Standing.IsUnlocked)
            .ThenByDescending(r => r.Match.Modules.Count > 0 ? r.Match.Modules.Max(m => m.Grade) : 0)
            .ThenBy(r => r.Index)
            .Select(r => r.Match)
            .ToList();
    }

    /// <summary>Every word appears in <paramref name="text"/>, a trailing plural "s" forgiven.</summary>
    private static bool AllWordsIn(IEnumerable<string> words, string text)
        => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)
                          || (w.Length > 3 && w.EndsWith('s') && text.Contains(w[..^1], StringComparison.OrdinalIgnoreCase)));
}
