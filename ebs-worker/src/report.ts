import type { Deps } from './context';
import type { Env } from './env';

/**
 * What a failure means for whoever has to deal with it (the desktop apps sort theirs the same way, see
 * `Nexus.Core.Telemetry.FailureKind`):
 *
 * - `environmental`: Twitch or the network was unavailable. Logged; a later try may work.
 * - `userAction`: the broadcaster has to sign in again. Logged; the desktop app asks them to.
 * - `fault`: a bug, bad data or a wrong setting of this service. Logged, and sent to Sentry when
 *   SENTRY_DSN is set, because only a change here fixes it.
 */
export type FailureKind = 'environmental' | 'userAction' | 'fault';

/** Repeats of one failure within this time are logged but not sent again (per isolate). */
const RESEND_AFTER_MS = 5 * 60_000;
const lastSent = new Map<string, number>();

/** Sorts an error whose catch site cannot tell. Anything not recognised is a fault: it should be seen. */
export function classify(error: unknown): FailureKind {
  const status = (error as { status?: unknown } | null)?.status;
  if (typeof status === 'number') return classifyStatus(status);
  if (!(error instanceof Error)) return 'fault';
  if (error.name === 'TimeoutError' || error.name === 'AbortError') return 'environmental';
  return /network|connection|fetch failed|timed out/i.test(error.message) ? 'environmental' : 'fault';
}

/** Twitch saying "later" is not ours to fix; Twitch saying the request was wrong is. */
export function classifyStatus(status: number): FailureKind {
  return status === 408 || status === 429 || status >= 500 ? 'environmental' : 'fault';
}

/**
 * The one place a caught error goes. Never throws and never waits. `area` says where it happened, in a few words that are the same
 * every time ("PubSub: broadcast"); put a channel id or anything else that varies in `detail`, which is only logged.
 */
export function report(deps: Pick<Deps, 'env' | 'waitUntil'>, area: string, error: unknown, kind: FailureKind = classify(error), detail = ''): void {
  const cause = error instanceof Error ? error : new Error(String(error));
  const line = `${area} failed${detail ? ` (${detail})` : ''}: ${cause.name}: ${cause.message}`;
  if (kind !== 'fault') {
    console.warn(line);
    return;
  }

  console.error(line, cause.stack ?? '');
  const sending = send(deps.env, area, cause);
  // Workers cancel whatever is still running once the response is out, unless it is registered.
  if (sending) deps.waitUntil?.(sending);
}

/** The failure as a Sentry event, or null when reporting is off or this one was sent a moment ago. */
function send(env: Env, area: string, error: Error): Promise<void> | null {
  const target = parseDsn(env.SENTRY_DSN);
  if (!target) return null;

  const key = `${area}|${error.name}|${error.message}`;
  const now = Date.now();
  if (now - (lastSent.get(key) ?? -Infinity) < RESEND_AFTER_MS) return null;
  if (lastSent.size >= 100) lastSent.clear();
  lastSent.set(key, now);

  // Built by hand from these fields only. The request is never included: it holds the broadcaster's token
  // and the caller's address.
  const event = {
    event_id: crypto.randomUUID().replaceAll('-', ''),
    timestamp: now / 1000,
    platform: 'javascript',
    level: 'error',
    server_name: 'ednexus-ebs',
    tags: { area },
    fingerprint: [area, error.name],
    exception: { values: [{ type: error.name, value: redact(env, error.message) }] },
    extra: { stack: redact(env, error.stack ?? '') },
  };
  const envelope = [{ event_id: event.event_id, dsn: env.SENTRY_DSN }, { type: 'event' }, event].map((part) => JSON.stringify(part)).join('\n');

  return fetch(target, { method: 'POST', body: envelope, headers: { 'content-type': 'application/x-sentry-envelope' }, signal: AbortSignal.timeout(10_000) })
    .then(async (response) => {
      await response.body?.cancel();
      if (!response.ok) console.warn(`Sentry did not take the report: HTTP ${response.status}`);
    })
    .catch((failure: unknown) => console.warn(`Sentry could not be reached: ${failure instanceof Error ? failure.message : failure}`));
}

/** `https://<key>@<host>/<project>` to the project's envelope endpoint; null when unset or malformed. */
export function parseDsn(dsn: string | undefined): string | null {
  if (!dsn) return null;
  const match = /^https:\/\/([0-9a-z]+)@([^/@]+)\/(\d+)$/i.exec(dsn.trim());
  if (!match) {
    console.warn('SENTRY_DSN is not a DSN of the form https://<key>@<host>/<project>; nothing is sent to Sentry.');
    return null;
  }
  return `https://${match[2]}/api/${match[3]}/envelope/?sentry_key=${match[1]}&sentry_version=7`;
}

/** Removes this service's own secrets, anything shaped like a token, and Twitch user ids. */
function redact(env: Env, text: string): string {
  for (const secret of [env.TWITCH_CLIENT_SECRET, env.TWITCH_EXTENSION_SECRET, env.TOKEN_ENCRYPTION_KEY])
    if (secret) text = text.replaceAll(secret, '***');
  return text.replace(/[\w-]{24,}/g, '***').replace(/\b\d{5,}\b/g, '<id>');
}
