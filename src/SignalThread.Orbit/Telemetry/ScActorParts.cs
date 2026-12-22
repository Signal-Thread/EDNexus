namespace SignalThread.Orbit.Telemetry;

/// <summary>A named location (<c>LocationName</c>).</summary>
/// <param name="Id">Stable, non-localised record name.</param>
/// <param name="DisplayName">Localised name, as the player sees it.</param>
public sealed record ScLocationName(string Id, string DisplayName)
{
    /// <summary>The display name, or the id when the game sent no display name.</summary>
    public string Name => DisplayName.Length > 0 ? DisplayName : Id;

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>Where the player is in the star map, and the law there (<c>ActorLocation</c>).</summary>
/// <param name="Hierarchy">Outermost first (system, planet, moon, then the local location); cut at the first location hidden from the star map.</param>
/// <param name="Jurisdiction">The law jurisdiction, as the HUD names it; null outside any jurisdiction.</param>
/// <param name="ArmisticeZone">True inside an armistice zone.</param>
public sealed record ScLocation(IReadOnlyList<ScLocationName> Hierarchy, ScLocationName? Jurisdiction, bool ArmisticeZone)
{
    /// <summary>The star system (outermost entry), or null when the hierarchy is empty.</summary>
    public ScLocationName? System => Hierarchy.Count > 0 ? Hierarchy[0] : null;

    /// <summary>The innermost named location, or null when the hierarchy is empty.</summary>
    public ScLocationName? Local => Hierarchy.Count > 0 ? Hierarchy[^1] : null;

    /// <summary>"Stanton › microTech › New Babbage" style path of display names.</summary>
    public string Path => string.Join(" › ", Hierarchy.Select(h => h.Name));
}

/// <summary>Details of the tracked contract (<c>ContractDetails</c>), as the HUD shows them.</summary>
/// <param name="ContractId">Contract definition id, stable across accepts; null when the contract has none.</param>
/// <param name="Title">Localised title, without HUD markup; null when the game sent none.</param>
/// <param name="GiverName">Localised contract giver; null when the contract has none.</param>
/// <param name="CurrentObjective">Top objective of the HUD list; null while no active objective is visible.</param>
/// <param name="ObjectivesCompleted">Visible objectives completed.</param>
/// <param name="ObjectivesTotal">Visible objectives active or completed.</param>
/// <param name="EndsAt">When the contract times out (UTC); null when it has no time limit.</param>
public sealed record ScContractDetails(
    string? ContractId,
    string? Title,
    string? GiverName,
    string? CurrentObjective,
    uint ObjectivesCompleted,
    uint ObjectivesTotal,
    DateTimeOffset? EndsAt);

/// <summary>
/// The contract the player tracks (<c>ActorContract</c>). The game sends the details once per
/// <see cref="Revision"/>; <see cref="ScTelemetryClient"/> keeps the last ones received for that revision.
/// </summary>
/// <param name="Revision">Changes whenever any value in the details changes; never 0 here.</param>
/// <param name="Details">The details for <see cref="Revision"/>, or null until they arrive.</param>
public sealed record ScTrackedContract(uint Revision, ScContractDetails? Details)
{
    /// <summary>True while the details of the current revision have not arrived yet.</summary>
    public bool DetailsPending => Details is null;
}
