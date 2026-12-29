import type { Deps } from './context';
import { getState, removeState } from './db/state';
import { dueChannels, endTelling, leaveTelling, retryTelling, type Telling } from './db/viewers';
import { report } from './report';
import { broadcast, type PubSubResult } from './twitch/pubsub';

/**
 * Broadcast to viewers already watching so their open card hides immediately. The extension recognises
 * `offline`; `v` matches the snapshot schema so older frontends don't reject it as a newer version.
 */
export const OFFLINE_MESSAGE = JSON.stringify({ v: 1, offline: true });

/** Set on a failed clear's 502 when the snapshot was removed and only the offline broadcast failed. */
export const SNAPSHOT_REMOVED_HEADER = 'X-EDNexus-Snapshot-Removed';

/** Sends before leaving a channel that keeps changing underneath to the cron. */
const MAX_SENDS = 3;

/** With MAX_SENDS each, within the 50 subrequests a run may make on the free plan. */
const MAX_RECONCILED_PER_RUN = 10;

/** As long as the desktop app keeps retrying an offline message (EbsCleanupQueue.MaxOfflineNotifyRetry). */
const GIVE_UP_AFTER_MS = 24 * 3_600_000;

/**
 * Tells viewers what is stored for the channel now: the card, or that it is offline. A Worker has no per-channel lock,
 * so a newer publish or clear can land while a message is on its way, and Twitch may deliver the two in either order.
 * Hence it sends what is stored rather than what the caller stored, looks again once Twitch has answered, and sends
 * again if that has changed: whichever message is delivered last, its sender then sees the current state and corrects it.
 *
 * `telling` was recorded with the change. It is forgotten only when the last send was of what is still stored and Twitch
 * took it; after anything else, including the Worker being stopped anywhere in here, reconcileViewers finishes the job.
 *
 * `result` is how viewers were left, `published` meaning with what is stored; `stored` is what that is.
 */
export async function tellViewers(deps: Deps, telling: Telling): Promise<{ result: PubSubResult; stored: string }> {
  const read = async () => (await getState(deps, telling.channelId)) ?? OFFLINE_MESSAGE;
  let stored = await read();
  let sent: string;
  let result: PubSubResult;
  let sends = 0;
  let unanswered = false;
  do {
    sent = stored;
    result = await broadcast(deps, telling.channelId, sent); // reports a failure itself
    unanswered ||= result === 'unanswered';
    stored = await read();
  } while (stored !== sent && ++sends < MAX_SENDS);
  if (result === 'published' && stored !== sent) result = 'failed';

  try {
    // Even after a success, an unanswered message may still be delivered on top of it, so that is sent again later.
    if (result === 'published' && !unanswered) await endTelling(deps, telling);
    else await leaveTelling(deps, telling, unanswered);
  } catch (error) {
    // Twitch has answered, so the caller still gets that answer. The record stays, at worst costing a repeated message.
    report(deps, 'Viewer sync: save', error);
  }
  return { result, stored };
}

/**
 * Takes a channel's card off the air for DELETE /api/update-state (the broadcaster switched the card off).
 * The snapshot is removed whatever PubSub does, since it is what leaks to future viewers; the result says whether
 * viewers already watching were told, so the caller can decide whether that failure is worth a retry. A clear
 * overtaken by a newer publish counts as told: retrying it would take the new card down. Null when `token` was retired
 * meanwhile: whatever retired it has dealt with the card.
 */
export async function clearChannel(deps: Deps, channelId: string, token: string): Promise<{ viewersTold: boolean } | null> {
  const telling = await removeState(deps, channelId, token);
  if (!telling) return null;
  const { result, stored } = await tellViewers(deps, telling);
  return { viewersTold: result === 'published' || stored !== OFFLINE_MESSAGE };
}

/**
 * Tells viewers again wherever an operation could not confirm that they saw what is stored. It needs no token, so it
 * also finishes for a sign-in that has ended. One query when there is nothing to do.
 */
export async function reconcileViewers(deps: Deps): Promise<void> {
  for (const due of await dueChannels(deps, MAX_RECONCILED_PER_RUN)) {
    try {
      const telling = await retryTelling(deps, due);
      if (!telling) continue;
      const { result } = await tellViewers(deps, telling);
      if (result === 'published' || deps.now().getTime() - Date.parse(telling.since) < GIVE_UP_AFTER_MS) continue;

      await endTelling(deps, telling);
      const error = new Error(`Gave up telling viewers what is stored after a day; the last attempt ended "${result}".`);
      report(deps, 'PubSub: reconcile viewers', error, 'fault', `channel ${due.channelId}; an open card may be out of date until it is reloaded`);
    } catch (error) {
      report(deps, 'PubSub: reconcile viewers', error, undefined, `channel ${due.channelId}; will retry`); // the others still get their turn
    }
  }
}
