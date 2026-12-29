import { iso, type Deps } from '../context';
import { sha256Hex } from '../crypto';
import { beginTelling, type Telling } from './viewers';

// A snapshot belongs to the sign-in that published it. The writes and deletes below are conditional, in the same
// statement, on the caller's token still being the channel's live one, and db/tokens.ts drops the snapshot in the same
// transaction that revokes or replaces the token. So a stored snapshot is always the current sign-in's, and a request
// that outlived its own sign-in can neither store one nor remove the one that replaced it.
//
// Every change also records, in the same transaction, that viewers have yet to be told (db/viewers.ts). Pass the
// `Telling` it returns to tellViewers.

/** Runs `change` (which must do nothing unless `condition` holds) and records it for the viewers. Null when it did not hold. */
async function changeState(deps: Deps, channelId: string, condition: string, bindings: unknown[], change: D1PreparedStatement): Promise<Telling | null> {
  const { telling, statements } = beginTelling(deps, channelId, condition, bindings);
  const [begun] = await deps.db.batch([...statements, change]);
  return (begun?.meta.changes ?? 0) > 0 ? telling : null;
}

/** Stores the compact JSON of a channel's last published state. Null, storing nothing, when `token` is no longer live. */
export async function setState(deps: Deps, channelId: string, token: string, stateJson: string): Promise<Telling | null> {
  const live = 'EXISTS (SELECT 1 FROM broadcaster_tokens WHERE channel_id = ? AND token_hash = ? AND is_twitch_grant_valid = 1)';
  const bindings = [channelId, await sha256Hex(token)];
  const store = deps.db
    .prepare(
      `INSERT INTO channel_state (channel_id, state_json, updated_at) SELECT ?, ?, ? WHERE ${live}
       ON CONFLICT(channel_id) DO UPDATE SET state_json = excluded.state_json, updated_at = excluded.updated_at`,
    )
    .bind(channelId, stateJson, iso(deps.now()), ...bindings);
  return changeState(deps, channelId, live, bindings, store);
}

/**
 * The stored state JSON, or null when there is none or it is older than CHANNEL_STATE_MAX_AGE_HOURS.
 * Past the limit counts as gone even before the cron has deleted the row; an unparseable timestamp is
 * treated as expired (failing closed keeps an unreadable row from being served forever).
 */
export async function getState(deps: Deps, channelId: string): Promise<string | null> {
  const row = await deps.db
    .prepare('SELECT state_json, updated_at FROM channel_state WHERE channel_id = ?')
    .bind(channelId)
    .first<{ state_json: string; updated_at: string }>();
  if (!row) return null;

  const maxAgeHours = deps.config.channelStateMaxAgeHours;
  if (maxAgeHours > 0) {
    const updated = Date.parse(row.updated_at);
    if (Number.isNaN(updated) || deps.now().getTime() - updated > maxAgeHours * 3_600_000) return null;
  }
  return row.state_json;
}

/** Forgets the snapshot, if any. Null, changing nothing, when `token` is no longer the channel's live one. */
export async function removeState(deps: Deps, channelId: string, token: string): Promise<Telling | null> {
  const live = 'EXISTS (SELECT 1 FROM broadcaster_tokens WHERE channel_id = ? AND token_hash = ?)';
  const bindings = [channelId, await sha256Hex(token)];
  const remove = deps.db.prepare(`DELETE FROM channel_state WHERE channel_id = ? AND ${live}`).bind(channelId, ...bindings);
  return changeState(deps, channelId, live, bindings, remove);
}

/** Forgets a snapshot whose channel has no sign-in at all, so nobody is left who could clear it. Null when there was none. */
export async function removeOrphanedState(deps: Deps, channelId: string): Promise<Telling | null> {
  const noSignIn = 'NOT EXISTS (SELECT 1 FROM broadcaster_tokens WHERE channel_id = ?)';
  const remove = deps.db.prepare(`DELETE FROM channel_state WHERE channel_id = ? AND ${noSignIn}`).bind(channelId, channelId);
  return changeState(deps, channelId, `EXISTS (SELECT 1 FROM channel_state WHERE channel_id = ?) AND ${noSignIn}`, [channelId, channelId], remove);
}

/**
 * Deletes snapshots older than the limit, leaving the cron to tell viewers who still have one open (the extension only
 * marks an old card as out of date). Returns how many.
 */
export async function pruneExpiredState(deps: Deps): Promise<number> {
  const maxAgeHours = deps.config.channelStateMaxAgeHours;
  if (maxAgeHours <= 0) return 0;
  const now = iso(deps.now());
  const cutoff = iso(new Date(deps.now().getTime() - maxAgeHours * 3_600_000));
  const [, deleted] = await deps.db.batch([
    deps.db
      .prepare(
        `INSERT INTO viewer_sync (channel_id, op_id, since, attempts, in_flight_until, due_at)
         SELECT channel_id, lower(hex(randomblob(16))), ?, 0, ?, ? FROM channel_state WHERE updated_at < ?`,
      )
      .bind(now, now, now, cutoff),
    deps.db.prepare('DELETE FROM channel_state WHERE updated_at < ?').bind(cutoff),
  ]);
  return deleted?.meta.changes ?? 0;
}
