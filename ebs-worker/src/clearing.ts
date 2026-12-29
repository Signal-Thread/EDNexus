import type { Deps } from './context';
import { getState, removeState } from './db/state';
import { broadcast, type PubSubResult } from './twitch/pubsub';

/**
 * Broadcast to viewers already watching so their open card hides immediately. The extension recognises
 * `offline`; `v` matches the snapshot schema so older frontends don't reject it as a newer version.
 */
export const OFFLINE_MESSAGE = JSON.stringify({ v: 1, offline: true });

/** Set on a failed clear's 502 when the snapshot was removed and only the offline broadcast failed. */
export const SNAPSHOT_REMOVED_HEADER = 'X-EDNexus-Snapshot-Removed';

/** Sends before giving up on a channel that keeps changing underneath: whoever changed it last is telling viewers too. */
const MAX_SENDS = 3;

/**
 * Tells viewers what is stored for the channel now: the card, or that it is offline. A Worker has no per-channel lock,
 * so a newer publish or clear can land while a message is on its way, and Twitch may deliver the two in either order.
 * Hence it sends what is stored rather than what the caller stored, looks again once Twitch has answered, and sends
 * again if that has changed: whichever message is delivered last, its sender then sees the current state and corrects it.
 *
 * `result` is the first send's, which is the caller's own unless it had already been superseded; `showing` is what
 * viewers were left with.
 */
export async function tellViewers(deps: Deps, channelId: string): Promise<{ result: PubSubResult; showing: string }> {
  const stored = async () => (await getState(deps, channelId)) ?? OFFLINE_MESSAGE;
  let showing = await stored();
  const result = await broadcast(deps, channelId, showing);
  for (let sends = 1; sends < MAX_SENDS; sends++) {
    const current = await stored();
    if (current === showing) break;
    showing = current;
    await broadcast(deps, channelId, showing); // a failure is reported there
  }
  return { result, showing };
}

/**
 * Takes a channel's card off the air for DELETE /api/update-state (the broadcaster switched the card off).
 * The snapshot is removed whatever PubSub does, since it is what leaks to future viewers; the result says whether
 * viewers already watching were told, so the caller can decide whether that failure is worth a retry. A clear
 * overtaken by a newer publish counts as told: retrying it would take the new card down.
 */
export async function clearChannel(deps: Deps, channelId: string, token: string): Promise<{ viewersTold: boolean }> {
  await removeState(deps, channelId, token);
  const { result, showing } = await tellViewers(deps, channelId);
  return { viewersTold: result === 'published' || showing !== OFFLINE_MESSAGE };
}
