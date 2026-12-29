import { iso, type Deps } from '../context';

// One viewer_sync row per operation, not per channel. Each operation can only vouch for its own messages: a clear whose
// offline message arrived says nothing about an older publish still on its way, which may land after it. So an operation
// removes its own row, once a send of what is stored has been confirmed, and takes over only the rows of operations
// that are over (`in_flight_until` has passed), whose messages its own is certain to follow.

/**
 * How long an operation's messages may still be on their way: longer than a request can spend sending (3 sends of at
 * most 10 seconds), and the time allowed for Twitch to deliver a message it never answered for.
 */
export const IN_FLIGHT_MS = 60_000;
const MAX_BACKOFF_MINUTES = 60;

/** One operation that is telling a channel's viewers something. */
export interface Telling {
  channelId: string;
  opId: string;
  since: string;
  attempts: number;
}

/** For a transaction that changes what viewers should see: what to run in it, and the operation it records. */
export function beginTelling(
  deps: Deps,
  channelId: string,
  condition: string,
  bindings: unknown[],
  earlier?: { since: string; attempts: number },
): { telling: Telling; statements: [D1PreparedStatement, D1PreparedStatement] } {
  const now = deps.now();
  const until = iso(new Date(now.getTime() + IN_FLIGHT_MS));
  const telling: Telling = { channelId, opId: crypto.randomUUID(), since: earlier?.since ?? iso(now), attempts: earlier?.attempts ?? 0 };
  return {
    telling,
    statements: [
      deps.db
        .prepare(
          `INSERT INTO viewer_sync (channel_id, op_id, since, attempts, in_flight_until, due_at)
           SELECT ?, ?, ?, ?, ?, ? WHERE ${condition}`,
        )
        .bind(channelId, telling.opId, telling.since, telling.attempts, until, until, ...bindings),
      deps.db
        .prepare(
          `DELETE FROM viewer_sync WHERE channel_id = ? AND op_id != ? AND in_flight_until <= ?
             AND EXISTS (SELECT 1 FROM viewer_sync WHERE channel_id = ? AND op_id = ?)`,
        )
        .bind(channelId, telling.opId, iso(now), channelId, telling.opId),
    ],
  };
}

/** Channels the cron should look at, longest waiting first. */
export async function dueChannels(deps: Deps, limit: number): Promise<{ channelId: string; since: string; attempts: number }[]> {
  const { results } = await deps.db
    .prepare(
      `SELECT channel_id AS channelId, MAX(since) AS since, MIN(attempts) AS attempts FROM viewer_sync
       WHERE due_at <= ? GROUP BY channel_id ORDER BY MIN(due_at) LIMIT ?`,
    )
    .bind(iso(deps.now()), limit)
    .all<{ channelId: string; since: string; attempts: number }>();
  return results;
}

/** Takes over a channel's leftover rows for another attempt. Null when another operation has done so meanwhile. */
export async function retryTelling(deps: Deps, due: { channelId: string; since: string; attempts: number }): Promise<Telling | null> {
  const { telling, statements } = beginTelling(
    deps,
    due.channelId,
    'EXISTS (SELECT 1 FROM viewer_sync WHERE channel_id = ? AND in_flight_until <= ?)',
    [due.channelId, iso(deps.now())],
    { since: due.since, attempts: due.attempts + 1 },
  );
  const [begun] = await deps.db.batch(statements);
  return (begun?.meta.changes ?? 0) > 0 ? telling : null;
}

/** Viewers have been told, or there is no more point in trying: forgets this operation, and only this one. */
export async function endTelling(deps: Deps, telling: Telling): Promise<void> {
  await deps.db.prepare('DELETE FROM viewer_sync WHERE channel_id = ? AND op_id = ?').bind(telling.channelId, telling.opId).run();
}

/** Leaves the operation for the cron. `unanswered`: Twitch may yet deliver one of its messages. */
export async function leaveTelling(deps: Deps, telling: Telling, unanswered: boolean): Promise<void> {
  const now = deps.now().getTime();
  const over = now + (unanswered ? IN_FLIGHT_MS : 0);
  // At the next run after the operation itself; then after 1, 2, 4... minutes, up to an hour.
  const backoff = telling.attempts === 0 ? 0 : Math.min(MAX_BACKOFF_MINUTES, 2 ** (telling.attempts - 1)) * 60_000;
  await deps.db
    .prepare('UPDATE viewer_sync SET in_flight_until = ?, due_at = ? WHERE channel_id = ? AND op_id = ?')
    .bind(iso(new Date(over)), iso(new Date(Math.max(over, now + backoff))), telling.channelId, telling.opId)
    .run();
}
