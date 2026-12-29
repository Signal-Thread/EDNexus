using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.State;

/// <summary>The one rule for who the commander is, and what a switch promises readers of the state.</summary>
public class CommanderEpochTests
{
    private static JournalEntry Entry(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), json);
        return entry;
    }

    private static JournalEntry Commander(string? fid, string? name) => Entry(
        $$"""{ "timestamp":"2026-12-01T10:00:00Z", "event":"Commander"{{(fid is null ? "" : $", \"FID\":\"{fid}\"")}}{{(name is null ? "" : $", \"Name\":\"{name}\"")}} }""");

    private static JournalEntry LoadGame(string? fid, string? name, string ship = ", \"Ship\":\"python\"") => Entry(
        $$"""{ "timestamp":"2026-12-01T10:00:01Z", "event":"LoadGame"{{(fid is null ? "" : $", \"FID\":\"{fid}\"")}}{{(name is null ? "" : $", \"Commander\":\"{name}\"")}}{{ship}} }""");

    private static readonly JournalEntry Location = Entry(
        """{ "timestamp":"2026-12-01T10:00:02Z", "event":"Location", "StarSystem":"Deciat", "Docked":false }""");

    [Theory]
    [InlineData("F1", "Alpha", "F1", "Alpha", false)]
    [InlineData("F1", "Alpha", "f1", "Renamed", false)]   // the id decides: a rename
    [InlineData("F1", "Alpha", "F2", "Alpha", true)]      // the id decides: a reused name
    [InlineData("F1", "Alpha", null, "ALPHA", false)]
    [InlineData(null, "Alpha", "F1", "alpha", false)]     // learns the id
    [InlineData("F1", "Alpha", null, "Bravo", true)]
    [InlineData(null, "Alpha", "F2", "Bravo", true)]
    [InlineData("F1", null, null, "Alpha", false)]        // nothing to compare: no evidence of a switch
    [InlineData("F1", "Alpha", null, null, false)]
    [InlineData("F1", "Alpha", "", "", false)]
    public void Only_a_different_commander_starts_a_new_epoch(string? fid, string? name, string? nextFid, string? nextName, bool switches)
    {
        var tracker = new CommanderEpochTracker();
        Assert.False(tracker.Identify(fid, name));   // the first identification is not a switch
        Assert.Equal(0, tracker.Current.Number);

        Assert.Equal(switches, tracker.Identify(nextFid, nextName));
        Assert.Equal(switches ? 1 : 0, tracker.Current.Number);
    }

    [Fact]
    public void Missing_parts_are_learned_within_an_epoch_and_never_carried_into_the_next()
    {
        var tracker = new CommanderEpochTracker();
        Assert.False(tracker.Current.IsIdentified);
        tracker.Observe(Commander(null, "Alpha"));
        tracker.Observe(LoadGame("F1", "Alpha"));
        Assert.Equal(new CommanderEpoch(0, "F1", "Alpha"), tracker.Current);

        tracker.Observe(Commander(null, "Bravo"));
        Assert.Equal(new CommanderEpoch(1, null, "Bravo"), tracker.Current);   // not Alpha's id

        tracker.Observe(Commander("F1", "Alpha"));
        Assert.Equal(2, tracker.Current.Number);   // back again is a new epoch, not the old one
    }

    [Fact]
    public void No_handler_of_the_new_commanders_event_sees_the_old_epoch_or_data()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        var seen = new List<(string Phase, CommanderEpoch Epoch, string? Name, string? System)>();
        // Subscribed by name before the tracker even exists.
        bus.Subscribe("Commander", _ => seen.Add(("named", state.Epoch, state.Name, state.StarSystem)));
        _ = new StateTracker(bus, state);
        bus.SubscribeAny(e => { if (e.Event == "Commander") seen.Add(("any", state.Epoch, state.Name, state.StarSystem)); });

        bus.Publish(Commander("F1", "Alpha"));
        bus.Publish(Location);
        seen.Clear();
        bus.Publish(Commander("F2", "Bravo"));

        var bravo = new CommanderEpoch(1, "F2", "Bravo");
        Assert.Equal([("any", bravo, "Bravo", null), ("named", bravo, "Bravo", null)], seen);
    }

    [Fact]
    public void No_change_notification_pairs_the_new_name_or_epoch_with_old_data()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        bus.Publish(Commander("F1", "Alpha"));
        bus.Publish(Location);
        state.Cargo["gold"] = 5;

        var mixed = new List<string>();
        void Check(string what)
        {
            var old = state.StarSystem is not null || !state.Cargo.IsEmpty;
            if (old && (state.Epoch.Number != 0 || state.Name == "Bravo")) mixed.Add(what);
        }
        state.PropertyChanged += (_, e) => Check(e.PropertyName!);
        state.CargoChanged += () => Check("cargo");
        bus.Publish(Commander("F2", "Bravo"));

        Assert.Empty(mixed);
        Assert.Equal("Bravo", state.Name);
    }

    [Fact]
    public void The_state_is_warm_again_only_when_the_new_commanders_location_is_in()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        bus.Publish(Commander("F1", "Alpha"));
        Assert.True(state.IsWarm);                    // the first commander switches from nobody
        bus.Publish(Commander("F1", "Renamed"));
        Assert.True(state.IsWarm);

        bus.Publish(Commander("F2", "Bravo"));
        Assert.False(state.IsWarm);
        bus.Publish(LoadGame("F2", "Bravo"));
        Assert.False(state.IsWarm);

        string? systemWhenWarm = null;
        state.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CommanderState.IsWarm)) systemWhenWarm = state.StarSystem; };
        bus.Publish(Location);
        Assert.True(state.IsWarm);
        Assert.Equal("Deciat", systemWhenWarm);
    }

    [Fact]
    public void Cqc_which_sends_no_location_does_not_hold_the_state_back_for_good()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        bus.Publish(Commander("F1", "Alpha"));
        bus.Publish(Commander("F2", "Bravo"));
        bus.Publish(LoadGame("F2", "Bravo", ship: ""));
        Assert.True(state.IsWarm);
    }

    [Fact]
    public void Something_built_while_the_commander_switched_is_built_again()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        bus.Publish(Commander("F1", "Alpha"));
        bus.Publish(Location);

        var builds = 0;
        var built = state.ReadOneCommander(() =>
        {
            var system = state.StarSystem;
            if (builds++ == 0) bus.Publish(Commander("F2", "Bravo"));
            return (system, state.Name);
        });

        Assert.Equal((null, "Bravo"), built);
        Assert.Equal(2, builds);
    }
}

/// <summary>
/// Every public member of <see cref="CommanderState"/> has to be decided on: either
/// <c>StateTracker.ResetPerCommanderState</c> clears it, or it is listed here as shared by all commanders.
/// </summary>
public class CommanderStateScopeTests
{
    /// <summary>Not cleared by a switch, and why.</summary>
    private static readonly HashSet<string> Shared =
    [
        nameof(CommanderState.Epoch),         // says who it is
        nameof(CommanderState.Name),          // the new commander's, set last
        nameof(CommanderState.IsWarm),        // about the switch itself
        nameof(CommanderState.LastUpdated),   // when the journal last said anything
        "OnFoot.Names",                       // what the game calls an item
    ];

    [Fact]
    public void A_switch_clears_every_member_that_is_not_listed_as_shared()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        var fresh = new CommanderState();
        _ = new StateTracker(bus, state);
        Publish(bus, "F1", "Alpha");

        var members = Members(state, "").Where(m => !Shared.Contains(m.Name)).ToList();
        foreach (var (name, owner, property) in members) Fill(name, owner, property);

        var pristine = Members(fresh, "").ToDictionary(m => m.Name, m => Describe(m.Property.GetValue(m.Owner)));
        foreach (var (name, owner, property) in members.Where(m => m.Property.CanWrite || IsCollection(m.Property)))
            Assert.True(Describe(property.GetValue(owner)) != pristine[name], $"{name} was not filled, so this test says nothing about it");

        Publish(bus, "F2", "Bravo");

        var leaked = members.Where(m => Describe(m.Property.GetValue(m.Owner)) != pristine[m.Name]).Select(m => m.Name);
        Assert.True(!leaked.Any(),
            "Kept from the previous commander: " + string.Join(", ", leaked)
            + ". Clear it in StateTracker.ResetPerCommanderState, or list it as shared here.");
    }

    private static void Publish(JournalEventBus bus, string fid, string name)
    {
        Assert.True(JournalEntry.TryParse(
            $$"""{ "timestamp":"2026-12-01T10:00:00Z", "event":"Commander", "FID":"{{fid}}", "Name":"{{name}}" }""", false, out var e));
        bus.Publish(e);
    }

    /// <summary>The public properties, with those of the nested inventories in place of the inventories.</summary>
    private static IEnumerable<(string Name, object Owner, PropertyInfo Property)> Members(object owner, string prefix)
    {
        foreach (var p in owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.PropertyType == typeof(MaterialsInventory) || p.PropertyType == typeof(OnFootInventory))
                foreach (var inner in Members(p.GetValue(owner)!, p.Name + ".")) yield return inner;
            else
                yield return (prefix + p.Name, owner, p);
        }
    }

    private static bool IsCollection(PropertyInfo p)
        => p.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(p.PropertyType);

    private static void Fill(string name, object owner, PropertyInfo p)
    {
        if (p.GetValue(owner) is ConcurrentDictionary<string, int> counts) { counts["x"] = 7; return; }
        if (!p.CanWrite) return;   // derived from others

        var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        object value =
            type == typeof(string) ? "x"
            : type == typeof(bool) ? !(bool)(p.GetValue(owner) ?? false)
            : type == typeof(DateTimeOffset) ? new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
            : type.IsEnum ? Enum.GetValues(type).Cast<object>().First(v => !v.Equals(p.GetValue(owner)))
            : type.IsPrimitive ? Convert.ChangeType(7, type)
            : type.IsClass ? RuntimeHelpers.GetUninitializedObject(type)
            : throw new InvalidOperationException($"{name}: teach this test to fill a {type.Name}");
        p.SetValue(owner, value);
    }

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        IEnumerable items => "[" + string.Join(",", items.Cast<object>()) + "]",
        _ when value.GetType().IsClass => "set",
        _ => value.ToString()!,
    };
}
