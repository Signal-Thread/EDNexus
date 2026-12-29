namespace EDNexus.Core.Exobio;

/// <summary>
/// Which species the commander has sampled on each body. A body grows one species per genus, so a
/// single sample settles that genus for good: selling the data or dying does not change what grows
/// there. Not thread-safe; the owning tracker guards it with its own lock.
/// </summary>
internal sealed class IdentifiedSpecies
{
    private readonly Dictionary<BodyKey, Dictionary<string, BioSpecies>> _byBody = new();

    /// <summary>Record a sampled species, replacing any earlier one of the same genus on that body.</summary>
    public void Add(BodyKey body, BioSpecies species)
    {
        if (!_byBody.TryGetValue(body, out var byGenus))
            _byBody[body] = byGenus = new Dictionary<string, BioSpecies>(StringComparer.OrdinalIgnoreCase);
        byGenus[species.GenusSymbol] = species;
    }

    /// <summary>Forget every body.</summary>
    public void Clear() => _byBody.Clear();

    /// <summary>The species sampled on a body, as a snapshot safe to hand out.</summary>
    public IReadOnlyList<BioSpecies> On(BodyKey body)
        => _byBody.TryGetValue(body, out var byGenus) ? byGenus.Values.ToList() : Array.Empty<BioSpecies>();
}
