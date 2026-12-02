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
        for (var i = 0; i < tokens.Length; i++)
        {
            var g = GradeToken().Match(tokens[i]);
            if (g.Success) minGrade = int.Parse(g.Groups[1].Value);
            else if (tokens[i].Equals("grade", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Length
                     && int.TryParse(tokens[i + 1], out var n) && n is >= 1 and <= 5) { minGrade = n; i++; }
            else words.Add(tokens[i].ToLowerInvariant());
        }

        if (words.Count == 0 && minGrade == 0)
            return standings.Select(s => new EngineerMatch(s, Array.Empty<(string, int)>())).ToList();

        var cat = catalog ?? EngineeringCatalog.Default;
        var phrase = string.Join(' ', words);
        // A blueprint shared by several modules (weapons, scanners, utilities) matches on its name plus
        // any one of those modules, so "overcharged multicannon" narrows to multi-cannons.
        var blueprintModules = cat.Blueprints
            .Where(_ => words.Count > 0)
            .SelectMany(b => b.Modules.Where(m => AllWordsIn(words, b.Name + " " + m)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool ModuleMatches(string module)
            => words.Count == 0
               || (Aliases.TryGetValue(phrase, out var exact)
                   ? string.Equals(module, exact, StringComparison.OrdinalIgnoreCase)
                   : AllWordsIn(words, module) || blueprintModules.Contains(module));

        var results = new List<(EngineerMatch Match, bool ByName, int Index)>();
        for (var i = 0; i < standings.Count; i++)
        {
            var e = standings[i].Engineer;
            var modules = e.Modules
                .Where(m => m.Value >= Math.Max(1, minGrade) && ModuleMatches(m.Key))
                .OrderByDescending(m => m.Value).ThenBy(m => m.Key)
                .Select(m => (m.Key, m.Value))
                .ToList();

            var byName = minGrade == 0 && words.Count > 0 && (AllWordsIn(words, e.Name) || AllWordsIn(words, e.System));
            if (modules.Count > 0 || byName)
                results.Add((new EngineerMatch(standings[i], modules), byName, i));
        }

        return results
            .OrderByDescending(r => r.ByName)                 // asking for an engineer by name means that one
            .ThenByDescending(r => r.Match.Standing.IsUnlocked)
            .ThenByDescending(r => r.Match.Modules.Count > 0 ? r.Match.Modules.Max(m => m.Grade) : 0)
            .ThenBy(r => r.Index)
            .Select(r => r.Match)
            .ToList();
    }

    /// <summary>
    /// Every word appears in <paramref name="text"/>, forgiving a trailing plural "s", hyphens, and — for
    /// longer words — missing spaces ("multicannon", "railgun"). Short words are not matched across
    /// word breaks, so "ram" finds Ram Tah and not "Elvira Martuuk".
    /// </summary>
    private static bool AllWordsIn(IEnumerable<string> words, string text)
    {
        var plain = text.Replace("-", " ");
        var squashed = Squash(text);
        return words.All(w =>
        {
            var word = w.Replace("-", " ");
            var haystack = word.Length >= 6 ? squashed : plain;
            if (word.Length >= 6) word = Squash(word);
            return haystack.Contains(word, StringComparison.OrdinalIgnoreCase)
                   || (word.Length > 3 && word.EndsWith('s') && haystack.Contains(word[..^1], StringComparison.OrdinalIgnoreCase));
        });
    }

    private static string Squash(string s) => s.Replace(" ", "").Replace("-", "");
}
