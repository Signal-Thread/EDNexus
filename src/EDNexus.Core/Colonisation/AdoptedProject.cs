using SignalThread.Elite.RavenColonial;

namespace EDNexus.Core.Colonisation;

/// <summary>
/// A shared-tracker project the commander adopted by pasting its id or link, rather than one found by
/// docking at its depot. Only the identity and a label are remembered: the live totals are always read
/// from the tracker, because squadmates keep delivering.
/// </summary>
/// <param name="BuildId">The tracker's project id (lower-case GUID for Raven Colonial).</param>
/// <param name="BuildName">The name the project carries on the tracker, for the picker.</param>
/// <param name="SystemName">The system the build is in, for the picker.</param>
/// <param name="MarketId">
/// The construction depot's market id when the tracker knows it. A local project with the same market id
/// is the same build, so its shared totals are read by this id instead of by matching the depot.
/// </param>
/// <param name="Adopted">When the commander adopted it; newest first in the picker.</param>
public sealed record AdoptedProject(
    string BuildId,
    string BuildName,
    string SystemName,
    long? MarketId,
    DateTimeOffset Adopted)
{
    /// <summary>What to call the project in a picker: its build name, else its system, else its id.</summary>
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(BuildName) ? BuildName
        : !string.IsNullOrWhiteSpace(SystemName) ? SystemName
        : BuildId;

    /// <summary>An adopted project for a shared project just fetched by id.</summary>
    public static AdoptedProject From(SharedProject project, string buildId, DateTimeOffset adopted) => new(
        BuildId: buildId,
        BuildName: project.BuildName,
        SystemName: project.SystemName,
        MarketId: project.MarketId is > 0 ? project.MarketId : null,
        Adopted: adopted);
}

/// <summary>
/// The on-disk form of an <see cref="AdoptedProject"/>. Tolerant like
/// <see cref="ColonisationProjectRecord"/>: a hand-edited or damaged entry is repaired or dropped by
/// <see cref="ToAdopted"/>, never thrown on.
/// </summary>
public sealed class AdoptedProjectRecord
{
    public string? BuildId { get; set; }
    public string? BuildName { get; set; }
    public string? SystemName { get; set; }
    public long? MarketId { get; set; }
    public DateTimeOffset Adopted { get; set; }

    public static AdoptedProjectRecord From(AdoptedProject project) => new()
    {
        BuildId = project.BuildId,
        BuildName = project.BuildName,
        SystemName = project.SystemName,
        MarketId = project.MarketId,
        Adopted = project.Adopted,
    };

    /// <summary>The adopted project, or null when the record carries no usable build id.</summary>
    public AdoptedProject? ToAdopted()
    {
        if (!RavenBuildId.TryParse(BuildId, out var id)) return null;
        return new AdoptedProject(
            BuildId: id,
            BuildName: BuildName?.Trim() ?? "",
            SystemName: SystemName?.Trim() ?? "",
            MarketId: MarketId is > 0 ? MarketId : null,
            Adopted: Adopted);
    }
}
