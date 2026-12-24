using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nexus.Core;
using Nexus.Core.Dashboard;
using Nexus.Core.Settings;

namespace OrbitOS.App.Settings;

/// <summary>
/// On OrbitOS's first run, copies the Star Citizen setup a player had in EDNexus's Star Citizen mode (#408):
/// the <c>StarCitizen</c> section of EDNexus's <c>settings.json</c> and the shared preferences that applied to it
/// (overlay, voice, keybind backup, the Star Citizen Discord opt-in).
/// </summary>
/// <remarks>
/// <para>Read-only on EDNexus's side: its file is opened for reading only, never written, moved or locked against
/// EDNexus. OrbitOS does not reference EDNexus, so the file is found from EDNexus's <see cref="AppIdentity"/>
/// and read with <see cref="System.Text.Json"/> against the format EDNexus wrote before the split.</para>
/// <para>Not imported, on purpose: crash-report and usage-statistics consent (a choice made for EDNexus; OrbitOS
/// asks its own), the install id, update and close-with-game preferences, the radio, and everything Elite.</para>
/// <para>Runs once: <see cref="OrbitOSSettings.ImportedFromEDNexus"/> records it, and the store only runs
/// importers on a first run anyway. Never throws: problems are logged and the player simply starts fresh.</para>
/// </remarks>
public sealed class EdNexusSettingsImporter : ISettingsImporter
{
    /// <summary>EDNexus's identity, as EDNexus declares it: its data folder is a sibling of OrbitOS's.</summary>
    internal static AppIdentity EdNexusIdentity { get; } = new("EDNexus");

    /// <summary>
    /// The Discord application id EDNexus writes by default. Only a different one (a player's own override) is
    /// carried across, so OrbitOS keeps using its own default.
    /// </summary>
    internal const string EdNexusDefaultDiscordApplicationId = "1557985945393827911";

    private readonly IReadOnlyList<string> _candidates;

    /// <summary>Imports from EDNexus's settings file in its usual places (see <see cref="DefaultCandidates"/>).</summary>
    public EdNexusSettingsImporter() : this(DefaultCandidates()) { }

    /// <param name="candidates">The files to try, in order; the first one that parses is used.</param>
    internal EdNexusSettingsImporter(IReadOnlyList<string> candidates) => _candidates = candidates;

    /// <summary>
    /// Where EDNexus keeps its settings: <c>settings.json</c> in its data folder, then the backup EDNexus keeps
    /// beside it (used when the file is damaged), then the old Documents location for an install that never
    /// started a version that moved it.
    /// </summary>
    internal static IReadOnlyList<string> DefaultCandidates()
    {
        var list = new List<string>();
        if (EdNexusIdentity.DataDirectory() is { } dir)
        {
            var main = Path.Combine(dir, "settings.json");
            list.Add(main);
            list.Add(main + ".bak");
        }
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrEmpty(documents)) list.Add(Path.Combine(documents, "EDNexus", "settings.json"));
        return list;
    }

    /// <inheritdoc />
    public bool TryImport(OrbitOSSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.ImportedFromEDNexus is not null) return false;

        using var source = ReadSource(out var path);
        if (source is null)
        {
            Trace.TraceInformation("Settings import: no EDNexus settings found; starting fresh.");
            return false;
        }

        var root = source.RootElement;
        if (!TrySection(root, "StarCitizen", out LegacyStarCitizen? sc) || sc is null)
        {
            Trace.TraceInformation($"Settings import: {path} has no usable Star Citizen section; starting fresh.");
            return false;
        }

        ApplyStarCitizen(sc, target);
        if (TrySection(root, "Discord", out LegacyDiscord? discord) && discord is not null) ApplyDiscord(discord, sc.DiscordPresence, target);
        if (TrySection(root, "Overlay", out OverlaySettings? overlay) && overlay is not null) ApplyOverlay(overlay, target);
        if (TrySection(root, "Voice", out VoiceSettings? voice) && voice is not null) ApplyVoice(voice, target);
        if (TrySection(root, "KeybindBackup", out KeybindBackupSettings? backup) && backup is not null) ApplyKeybindBackup(backup, target);

        target.ImportedFromEDNexus = DateTimeOffset.UtcNow;
        Trace.TraceInformation($"Settings import: imported the Star Citizen settings from {path}.");
        return true;
    }

    /// <summary>The first candidate that exists and holds a JSON object, or null. Opened read-only and shared.</summary>
    private JsonDocument? ReadSource(out string? path)
    {
        foreach (var candidate in _candidates)
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                using var stream = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    path = candidate;
                    return doc;
                }
                doc.Dispose();
                Trace.TraceWarning($"Settings import: {candidate} is not a settings document; skipped.");
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Settings import: could not read {candidate}: {ex.Message}");
            }
        }
        path = null;
        return null;
    }

    /// <summary>One section of the document, or false when it is absent or not in the expected shape (logged).</summary>
    private static bool TrySection<T>(JsonElement root, string name, out T? value) where T : class
    {
        value = null;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Object) return false;
        try
        {
            value = element.Deserialize<T>();
            return value is not null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            Trace.TraceWarning($"Settings import: skipped EDNexus's {name} section: {ex.Message}");
            return false;
        }
    }

    private static void ApplyStarCitizen(LegacyStarCitizen sc, OrbitOSSettings target)
    {
        target.TelemetryPort = sc.TelemetryPort;
        target.ReadPassphraseFromGame = sc.ReadPassphraseFromGame;
        target.TelemetryPassphrase = Blank(sc.TelemetryPassphrase);
        target.GameLogPath = Blank(sc.GameLogPath);
        target.SpeakAlerts = sc.SpeakAlerts;
        target.UseCommunityData = sc.UseCommunityData;
        // The CommunityDataOptIn key was only ever written true by the player's own choice, so a true answers the
        // first-run lookups prompt; anything else leaves it to be asked.
        target.CommunityDataPrompted = sc.UseCommunityData;
        target.ShieldAdvice = sc.ShieldAdvice;
        target.TabFollowOff = sc.TabFollowOff?.Where(a => !string.IsNullOrWhiteSpace(a)).ToList() ?? [];
        target.TabFollowDelaySeconds = Math.Max(0, sc.TabFollowDelaySeconds);
        target.OverlayShowsNetwork = sc.OverlayShowsNetwork;
        target.GameActionsEnabled = sc.GameActionsEnabled;
        target.ActionPad = sc.ActionPad?.Where(a => !string.IsNullOrWhiteSpace(a)).ToList() ?? [];
        target.Dashboard = sc.Dashboard ?? new();
    }

    /// <summary>
    /// EDNexus showed Star Citizen on Discord only while both its Discord switch and the Star Citizen opt-in were
    /// on; OrbitOS has one switch, on only when both were. The privacy toggles were shared with Elite.
    /// </summary>
    private static void ApplyDiscord(LegacyDiscord discord, bool starCitizenPresence, OrbitOSSettings target)
    {
        target.Discord.Enabled = discord.Enabled && starCitizenPresence;
        target.Discord.ShowLocation = discord.ShowSystem;
        target.Discord.ShowHandle = discord.ShowCommander;
        if (Blank(discord.ApplicationId) is { } id && id != EdNexusDefaultDiscordApplicationId)
            target.Discord.ApplicationId = id;
    }

    /// <summary>The overlay's on/off state and display choices; its place and its Elite widgets do not apply to OrbitOS.</summary>
    private static void ApplyOverlay(OverlaySettings overlay, OrbitOSSettings target)
    {
        target.Overlay.Enabled = overlay.Enabled;
        target.Overlay.OnlyWhenGameFocused = overlay.OnlyWhenGameFocused;
        target.Overlay.AlwaysVisible = overlay.AlwaysVisible;
        target.Overlay.ShowSeconds = overlay.ShowSeconds;
        target.Overlay.BackgroundOpacity = overlay.BackgroundOpacity;
    }

    private static void ApplyVoice(VoiceSettings voice, OrbitOSSettings target)
    {
        target.Voice.Enabled = voice.Enabled;
        target.Voice.VoiceName = Blank(voice.VoiceName);
        target.Voice.Volume = Math.Clamp(voice.Volume, 0, 100);
        target.Voice.DisabledCallouts = new HashSet<string>(voice.DisabledCallouts ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// On/off, a chosen folder and the snapshot count. With no folder chosen, OrbitOS backs up to its own
    /// default (<c>Backups\OrbitOS\Keybinds</c>); EDNexus's earlier snapshots stay where they are.
    /// </summary>
    private static void ApplyKeybindBackup(KeybindBackupSettings backup, OrbitOSSettings target)
    {
        target.KeybindBackup.Enabled = backup.Enabled;
        target.KeybindBackup.Folder = Blank(backup.Folder);
        target.KeybindBackup.KeepSnapshots = Math.Max(1, backup.KeepSnapshots);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>
    /// EDNexus's <c>StarCitizen</c> section as it was written before the split (its <c>StarCitizenSettings</c>),
    /// with the same defaults. <c>Enabled</c> and <c>DetectTelemetry</c> switched EDNexus's mode and have no
    /// counterpart here.
    /// </summary>
    private sealed class LegacyStarCitizen
    {
        public int TelemetryPort { get; set; } = 2942;
        public bool ReadPassphraseFromGame { get; set; } = true;
        public string? TelemetryPassphrase { get; set; }
        public string? GameLogPath { get; set; }
        public bool SpeakAlerts { get; set; } = true;
        [JsonPropertyName("CommunityDataOptIn")]
        public bool UseCommunityData { get; set; }
        public bool ShieldAdvice { get; set; }
        public bool DiscordPresence { get; set; }
        public List<string>? TabFollowOff { get; set; }
        public int TabFollowDelaySeconds { get; set; }
        public bool OverlayShowsNetwork { get; set; }
        public bool GameActionsEnabled { get; set; }
        public List<string>? ActionPad { get; set; }
        public DashboardSettings? Dashboard { get; set; }
    }

    /// <summary>EDNexus's <c>Discord</c> section (shared by its Elite and Star Citizen presence), with its defaults.</summary>
    private sealed class LegacyDiscord
    {
        public bool Enabled { get; set; }
        public bool ShowSystem { get; set; } = true;
        public bool ShowCommander { get; set; } = true;
        public string? ApplicationId { get; set; }
    }
}
