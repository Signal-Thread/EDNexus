using Sc.Game.Telemetry.V1;

namespace StarCitizen.Telemetry;

/// <summary>
/// Merges raw telemetry frames into <see cref="ScTelemetrySnapshot"/>s. Not thread-safe; one per stream.
/// <see cref="ScTelemetryClient"/> uses one per connection; use one directly to replay captured frames
/// (for example the JSON lines the CLI's <c>--dump</c> writes) or to drive sample data.
/// </summary>
/// <remarks>
/// A 5.0 frame (one with a <c>FrameHeader</c>) is complete: a sub-frame is present only while its data applies,
/// so a missing vehicle, weapons, turret or actor part means "none now". Pre-5.0 frames carry no header and may
/// carry only some parts, so a missing part keeps the last one. Either way the game frame (always present in
/// 5.0) and the tracked contract's details (sent once per revision) are kept until replaced.
/// </remarks>
public sealed class ScTelemetryState
{
    private const int EventLimit = 20;
    private readonly List<ScTelemetryEvent> _events = new();
    private readonly ScContractLatch _contract = new();
    private long _eventCount;
    private ScVehicle? _vehicle;
    private ScActor? _actor;
    private ScWeapons? _weapons;
    private ScTurret? _turret;
    private ScForceFeedback? _forceFeedback;
    private ScGameInfo? _game;
    private ScFrameHeader? _header;
    private long _frames;

    /// <summary>The snapshot after the last <see cref="Apply"/> (Empty before the first).</summary>
    public ScTelemetrySnapshot Current { get; private set; } = ScTelemetrySnapshot.Empty;

    /// <summary>
    /// Merges one frame received at <paramref name="now"/> and returns the new snapshot. A frame whose header
    /// repeats the previous frame's sequence is the same frame sent again: it is not merged a second time
    /// (its events are not counted twice) and <see cref="Current"/> is returned unchanged.
    /// </summary>
    public ScTelemetrySnapshot Apply(TelemetryStreamResponse frame, DateTimeOffset now)
    {
        if (frame.Header is { } repeat && _header is { } last && repeat.Sequence == last.Sequence) return Current;
        _frames++;
        var complete = frame.Header is not null;
        if (frame.Header is { } h) _header = ScTelemetryMapper.Map(h);
        if (frame.Game is { } g) _game = ScTelemetryMapper.Map(g);

        if (frame.Vehicle is { } vf)
        {
            // A vehicle frame with an empty state means "not in a vehicle".
            _vehicle = vf.State is { } vs && (vs.ClassName.Length > 0 || vs.Name.Length > 0) ? ScTelemetryMapper.Map(vs) : null;
        }
        else if (complete) _vehicle = null;

        if (frame.Actor is { } af)
        {
            if (af.State is { } st) _contract.Apply(st.TrackedContract);
            _actor = ScTelemetryMapper.Map(af, _actor, _contract.Current);
        }
        else if (complete) _actor = null;

        if (frame.Weapons is { } wf) _weapons = ScTelemetryMapper.Map(wf);
        else if (complete) _weapons = null;

        if (frame.Turret is { } tf) _turret = ScTelemetryMapper.Map(tf);
        else if (complete) _turret = null;

        if (frame.ForceFeedback is { } ff) _forceFeedback = ScTelemetryMapper.Map(ff);
        else if (complete) _forceFeedback = null;

        if (frame.Events is { } ef)
        {
            foreach (var e in ef.Events)
            {
                _events.Add(new ScTelemetryEvent(now, ScTelemetryMapper.Kind(e.Type)));
                _eventCount++;
                if (e.Type is GameEvent.Types.GameEventType.ActorDead) { _vehicle = null; _weapons = null; _turret = null; }
            }
            if (_events.Count > EventLimit) _events.RemoveRange(0, _events.Count - EventLimit);
        }
        if (_vehicle is null && !complete) _weapons = null;
        return Current = new ScTelemetrySnapshot(_vehicle, _actor, _events.ToArray(), _frames, now)
        {
            EventCount = _eventCount,
            Weapons = _weapons,
            Header = _header,
            Game = _game,
            Turret = _turret,
            ForceFeedback = _forceFeedback,
        };
    }
}

/// <summary>
/// Keeps the tracked contract's details across frames: the game sends <c>ActorContract.details</c> once per
/// revision, in the first frame of that revision or shortly after, and leaves it unset otherwise.
/// </summary>
internal sealed class ScContractLatch
{
    private uint _revision;
    private ScContractDetails? _details;

    /// <summary>The tracked contract, with the details latched for its revision; null while none is tracked.</summary>
    public ScTrackedContract? Current { get; private set; }

    /// <summary>
    /// Takes the tracked contract of one <c>ActorState</c>: null (untracked) or revision 0 clears it; a new revision
    /// without details is pending until they arrive; details replace the latched ones.
    /// </summary>
    public void Apply(ActorContract? contract)
    {
        if (contract is null || contract.Revision == 0)
        {
            _revision = 0;
            _details = null;
            Current = null;
            return;
        }
        if (contract.Details is { } d)
        {
            _details = ScTelemetryMapper.Map(d);
            _revision = contract.Revision;
        }
        else if (contract.Revision != _revision)
        {
            _details = null; // a new revision: the old details no longer apply
            _revision = contract.Revision;
        }
        if (Current is null || Current.Revision != _revision || !ReferenceEquals(Current.Details, _details))
            Current = new ScTrackedContract(_revision, _details);
    }
}
