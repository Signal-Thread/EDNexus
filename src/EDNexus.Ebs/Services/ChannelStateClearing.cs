using System.Text.Json;

namespace EDNexus.Ebs.Services;

/// <summary>What the EBS says when a card is taken off the air (see <see cref="ChannelViewers.ClearAsync"/>).</summary>
public static class ChannelStateClearing
{
    /// <summary>
    /// Set on a failed clear's <c>502</c> when the snapshot was removed and only the offline
    /// broadcast failed. A proxy in front of an unreachable EBS answers <c>502</c> too, so the status
    /// alone does not tell the desktop app its card is already gone.
    /// </summary>
    public const string SnapshotRemovedHeader = "X-EDNexus-Snapshot-Removed";

    /// <summary>
    /// Broadcast to viewers already watching so their open card hides immediately. The extension
    /// recognises <c>offline</c>; <c>v</c> matches the snapshot schema so older frontends don't
    /// reject it as a newer, unsupported version.
    /// </summary>
    public static readonly JsonElement OfflineMessage = JsonSerializer.SerializeToElement(new { v = 1, offline = true });
}
