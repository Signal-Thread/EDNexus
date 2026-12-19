namespace StarCitizen.GameLog;

/// <summary>Base of every event recognised in Game.log. <see cref="Timestamp"/> is the game's own UTC clock.</summary>
public abstract record GameLogEvent(DateTimeOffset Timestamp);

// ---------------------------------------------------------------- session / client

/// <summary>A new Game.log began (the game rewrites the file on every launch).</summary>
public sealed record LogStarted(DateTimeOffset Timestamp) : GameLogEvent(Timestamp);

/// <summary>The client's build, from <c>FileVersion:</c> (e.g. <c>4.10.193.11644</c>).</summary>
public sealed record GameVersionDetected(DateTimeOffset Timestamp, string Version) : GameLogEvent(Timestamp);

/// <summary>The release channel the executable runs from (LIVE, PTU, EPTU, TECH-PREVIEW, HOTFIX).</summary>
public sealed record ChannelDetected(DateTimeOffset Timestamp, string Channel) : GameLogEvent(Timestamp);

/// <summary>The player signed in. <paramref name="Handle"/> is the RSI handle.</summary>
public sealed record PlayerLoggedIn(DateTimeOffset Timestamp, string Handle) : GameLogEvent(Timestamp);

/// <summary>Matchmaking placed the client on a shard (server instance). Only the shard id is kept, never the address.</summary>
public sealed record JoinedShard(DateTimeOffset Timestamp, string Shard) : GameLogEvent(Timestamp);

/// <summary>The persistent universe finished loading for the client.</summary>
public sealed record EnteredUniverse(DateTimeOffset Timestamp) : GameLogEvent(Timestamp);

/// <summary>The player's character spawned.</summary>
public sealed record PlayerSpawned(DateTimeOffset Timestamp) : GameLogEvent(Timestamp);

/// <summary>The client disconnected from the server (<paramref name="Cause"/> is CIG's numeric code).</summary>
public sealed record Disconnected(DateTimeOffset Timestamp, string Cause, string Reason) : GameLogEvent(Timestamp);

/// <summary>The game started its local gRPC telemetry service at <paramref name="Address"/> (e.g. <c>127.0.0.1:2942</c>).</summary>
public sealed record TelemetryServiceListening(DateTimeOffset Timestamp, string Address) : GameLogEvent(Timestamp);

/// <summary>The game is closing.</summary>
public sealed record GameQuit(DateTimeOffset Timestamp, string Reason) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- location / travel

/// <summary>
/// The client asked for the inventory at a location, which it does when the player arrives somewhere
/// with a local inventory (stations, outposts, cities). <paramref name="Location"/> is the internal code,
/// e.g. <c>RR_P3_LEO</c>; see <see cref="ScNames.Location"/>.
/// </summary>
public sealed record LocationChanged(DateTimeOffset Timestamp, string Location) : GameLogEvent(Timestamp);

/// <summary>A quantum travel destination was selected (or a fuel estimate asked for it).</summary>
public sealed record QuantumTargetSelected(DateTimeOffset Timestamp, string Destination, string? Ship) : GameLogEvent(Timestamp);

/// <summary>The quantum drive arrived at its final destination.</summary>
public sealed record QuantumArrived(DateTimeOffset Timestamp, string? Ship) : GameLogEvent(Timestamp);

/// <summary>The player took (<paramref name="Boarded"/> true) or released the controls of a ship. <paramref name="Ship"/> is the class, e.g. <c>DRAK_Cutlass_Black</c>.</summary>
public sealed record ShipControlChanged(DateTimeOffset Timestamp, string Ship, bool Boarded) : GameLogEvent(Timestamp);

/// <summary>Entered (true) or left an armistice zone.</summary>
public sealed record ArmisticeChanged(DateTimeOffset Timestamp, bool Inside) : GameLogEvent(Timestamp);

/// <summary>Entered a jurisdiction (e.g. "Rough &amp; Ready", "Ungoverned", "Hurston Dynamics").</summary>
public sealed record JurisdictionEntered(DateTimeOffset Timestamp, string Jurisdiction) : GameLogEvent(Timestamp);

/// <summary>Entered (true) or left monitored space (comm-array coverage).</summary>
public sealed record MonitoredSpaceChanged(DateTimeOffset Timestamp, bool Inside) : GameLogEvent(Timestamp);

/// <summary>Entered (true) or left private property.</summary>
public sealed record PrivatePropertyChanged(DateTimeOffset Timestamp, bool Inside) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- contracts

/// <summary>What happened to a contract, from the HUD notification.</summary>
public enum ContractChange
{
    /// <summary>A contract was offered to the player.</summary>
    Offered,
    /// <summary>A party member shared a contract.</summary>
    Shared,
    /// <summary>The player accepted the contract.</summary>
    Accepted,
    /// <summary>The contract was completed.</summary>
    Completed,
    /// <summary>The contract failed.</summary>
    Failed,
    /// <summary>The player abandoned the contract.</summary>
    Abandoned,
    /// <summary>The contract was withdrawn before it was finished.</summary>
    Withdrawn,
}

/// <summary>A contract notification. <paramref name="MissionId"/> is set when the notification carried one.</summary>
public sealed record ContractUpdated(DateTimeOffset Timestamp, ContractChange Change, string Title, string? MissionId) : GameLogEvent(Timestamp);

/// <summary>A contract objective was added (<paramref name="Completed"/> false) or completed.</summary>
public sealed record ObjectiveUpdated(DateTimeOffset Timestamp, string Objective, bool Completed) : GameLogEvent(Timestamp);

/// <summary>The server ended a mission for the player (<paramref name="CompletionType"/>: Complete, Fail, Abandon, ...).</summary>
public sealed record MissionEnded(DateTimeOffset Timestamp, string MissionId, string CompletionType) : GameLogEvent(Timestamp);

/// <summary>A blueprint was received (crafting).</summary>
public sealed record BlueprintReceived(DateTimeOffset Timestamp, string Blueprint) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- money / shops

/// <summary>Another player sent aUEC to this player.</summary>
public sealed record FundsReceived(DateTimeOffset Timestamp, string From, long Amount) : GameLogEvent(Timestamp);

/// <summary>A purchase was requested at a shop kiosk. Whether it went through arrives as <see cref="ShopResult"/>.</summary>
public sealed record ShopPurchaseRequested(DateTimeOffset Timestamp, string Shop, string Item, int Quantity, decimal Price) : GameLogEvent(Timestamp);

/// <summary>The shop's answer to the last request (<paramref name="Success"/>; <paramref name="Kind"/> is Buying or Selling).</summary>
public sealed record ShopResult(DateTimeOffset Timestamp, string Shop, bool Success, string Kind) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- crime / health / combat

/// <summary>A crime was committed (e.g. "Trespassing").</summary>
public sealed record CrimeCommitted(DateTimeOffset Timestamp, string Crime) : GameLogEvent(Timestamp);

/// <summary>The CrimeStat rating changed (+1 increased, -1 decreased, 0 cleared).</summary>
public sealed record CrimeStatChanged(DateTimeOffset Timestamp, int Direction) : GameLogEvent(Timestamp);

/// <summary>An injury was detected. <paramref name="Severity"/> is Minor/Moderate/Severe, <paramref name="Tier"/> the medical tier needed.</summary>
public sealed record InjuryDetected(DateTimeOffset Timestamp, string Severity, string BodyPart, int? Tier) : GameLogEvent(Timestamp);

/// <summary>A med bed treated the player.</summary>
public sealed record MedBedHealed(DateTimeOffset Timestamp, string? Vehicle) : GameLogEvent(Timestamp);

/// <summary>The player's character died. <paramref name="Zone"/> is where, when the line says.</summary>
public sealed record PlayerDied(DateTimeOffset Timestamp, string Actor, string? Zone) : GameLogEvent(Timestamp);

/// <summary>
/// A kill involving the client player (Game.log 4.0.2-4.3 only; later builds keep combat server-side).
/// Names are internal (NPCs have long generated names).
/// </summary>
public sealed record ActorKilled(DateTimeOffset Timestamp, string Victim, string Zone, string Killer, string Weapon, string DamageType) : GameLogEvent(Timestamp);

// ---------------------------------------------------------------- social

/// <summary>A party member connected (true) or disconnected.</summary>
public sealed record PartyMemberChanged(DateTimeOffset Timestamp, string Member, bool Connected) : GameLogEvent(Timestamp);

/// <summary>Any other HUD notification, verbatim (markup stripped), so nothing the game says is lost.</summary>
public sealed record HudNotification(DateTimeOffset Timestamp, string Text, string? MissionId) : GameLogEvent(Timestamp);
