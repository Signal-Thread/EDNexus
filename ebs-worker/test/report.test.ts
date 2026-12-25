import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { classify, parseDsn, report } from '../src/report';
import { CRON_PRUNE, runScheduled } from '../src/scheduled';
import { bearer, makeEnv, makeWorld } from './helpers';

const DSN = 'https://abc123@o1.ingest.sentry.io/42';
const SENTRY = 'https://o1.ingest.sentry.io/api/42/envelope/?sentry_key=abc123&sentry_version=7';

describe('error reporting', () => {
  let sent: { url: string; body: string }[];
  let error: ReturnType<typeof vi.spyOn>;
  let warn: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    sent = [];
    error = vi.spyOn(console, 'error').mockImplementation(() => {});
    warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
      sent.push({ url, body: String(init.body) });
      return new Response('{}');
    });
  });
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it.each([
    ['a timeout', new DOMException('The operation timed out', 'TimeoutError'), 'environmental'],
    ['a lost connection', new TypeError('fetch failed'), 'environmental'],
    ['a Twitch 503', Object.assign(new Error('x'), { status: 503 }), 'environmental'],
    ['a rate limit', Object.assign(new Error('x'), { status: 429 }), 'environmental'],
    ['a request Twitch called wrong', Object.assign(new Error('x'), { status: 400 }), 'fault'],
    ['bad data', new SyntaxError('Unexpected token'), 'fault'],
    ['something that is not an error', 'oops', 'fault'],
  ])('sorts %s', (_name, value, kind) => expect(classify(value)).toBe(kind));

  it.each(['environmental', 'userAction'] as const)('only logs a failure that is %s', (kind) => {
    report({ env: { ...makeEnv().env, SENTRY_DSN: DSN } }, `only-log-${kind}`, new Error('nope'), kind, 'channel 1');
    expect(warn).toHaveBeenCalledWith(`only-log-${kind} failed (channel 1): Error: nope`);
    expect(sent).toHaveLength(0);
  });

  it('logs a fault and sends nothing without a DSN', () => {
    report({ env: makeEnv().env }, 'no-dsn', new Error('bug'));
    expect(error).toHaveBeenCalledOnce();
    expect(sent).toHaveLength(0);
  });

  it('sends a fault once, keeps the isolate alive for it, and logs every repeat', () => {
    const waitUntil = vi.fn();
    const deps = { env: { ...makeEnv().env, SENTRY_DSN: DSN }, waitUntil };
    report(deps, 'sends-once', new Error('bug'));
    report(deps, 'sends-once', new Error('bug'));
    expect(sent.map((s) => s.url)).toEqual([SENTRY]);
    expect(waitUntil).toHaveBeenCalledOnce();
    expect(error).toHaveBeenCalledTimes(2);
  });

  it('removes secrets, tokens and user ids from what it sends', () => {
    const env = { ...makeEnv().env, SENTRY_DSN: DSN };
    const token = 'abcdefghijklmnopqrstuvwxyz0123';
    report({ env }, 'redaction', new Error(`secret ${env.TWITCH_CLIENT_SECRET} token ${token} user 123456789`));
    const event = sent[0]!.body.split('\n')[2]!;
    expect(JSON.parse(event).exception.values[0].value).toBe('secret *** token *** user <id>');
    expect(event).not.toContain(token);
    expect(event).not.toContain(env.TWITCH_CLIENT_SECRET);
  });

  it('says so when Sentry refuses or cannot be reached, and never throws', async () => {
    const pending: Promise<unknown>[] = [];
    const deps = { env: { ...makeEnv().env, SENTRY_DSN: DSN }, waitUntil: (work: Promise<unknown>) => void pending.push(work) };
    vi.stubGlobal('fetch', async () => new Response('', { status: 429 }));
    report(deps, 'sentry-refuses', new Error('bug'));
    vi.stubGlobal('fetch', async () => { throw new TypeError('fetch failed'); });
    report(deps, 'sentry-down', new Error('bug'));
    await Promise.all(pending);
    expect(warn).toHaveBeenCalledWith('Sentry did not take the report: HTTP 429');
    expect(warn).toHaveBeenCalledWith('Sentry could not be reached: fetch failed');
  });

  it('answers 500 and reports it when a route throws', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    world.sqlite.exec('DROP TABLE broadcaster_tokens');
    const response = await world.request('/api/update-state', { method: 'POST', headers: bearer(token), body: '{}' });
    expect(response.status).toBe(500);
    expect(error).toHaveBeenCalledWith(expect.stringContaining('Request: POST /api/update-state failed'), expect.any(String));
  });

  it('reports a scheduled job that throws, and still fails the run', async () => {
    const world = makeWorld();
    world.sqlite.exec('DROP TABLE channel_state');
    await expect(runScheduled(world.env, CRON_PRUNE, world.clock.now)).rejects.toThrow();
    expect(error).toHaveBeenCalledWith(expect.stringContaining('Scheduled job'), expect.any(String));
  });

  it.each([
    ['refuses the request', () => new Response('invalid client', { status: 400 }), 1],
    ['says the token was already dead', () => new Response('Invalid token', { status: 400 }), 0],
  ])('signs out when Twitch %s, reporting only what is wrong', async (_name, answer, reports) => {
    const world = makeWorld();
    const { token } = await world.login();
    world.onFetch((call) => (call.url.endsWith('/oauth2/revoke') ? answer() : new Response(null, { status: 204 })));
    expect((await world.request('/oauth/revoke', { method: 'POST', headers: bearer(token) })).status).toBe(200);
    expect(error).toHaveBeenCalledTimes(reports);
  });

  it.each(['http://a@b/1', 'not a dsn', 'https://b/1'])('warns about a malformed DSN: %s', (dsn) => {
    expect(parseDsn(dsn)).toBeNull();
    expect(warn).toHaveBeenCalledOnce();
  });
});
