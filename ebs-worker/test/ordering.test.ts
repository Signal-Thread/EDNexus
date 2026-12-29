import { afterEach, describe, expect, it, vi } from 'vitest';
import { CRON_REFRESH, runScheduled } from '../src/scheduled';
import { bearer, gate, makeWorld, postState, pubsubCalls, type FetchCall, type TestWorld } from './helpers';

// Interleavings of operations that belong to different sign-ins (or to a clear and a publish), held open at
// their Twitch call. tests/EDNexus.Ebs.Tests/GrantOrderingTests.cs asserts the same outcomes for the ASP.NET service.

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

const OFFLINE = { v: 1, offline: true };
const OLD = { v: 1, headline: 'old' };
const NEW = { v: 1, headline: 'new' };

const isPubSub = (call: FetchCall) => call.url.startsWith('https://api.twitch.tv/helix/extensions/pubsub');
const isRefresh = (call: FetchCall) => call.url.startsWith('https://id.twitch.tv/oauth2/token') && call.body.includes('grant_type=refresh_token');
const message = (call: FetchCall) => JSON.parse(JSON.parse(call.body).message);
/** What viewers were told last: by when Twitch took the message, not by when it was sent. */
const lastMessage = (world: TestWorld) => message(world.answeredCalls.filter(isPubSub).at(-1)!);
const grantRow = (world: TestWorld) => world.sqlite.prepare('SELECT * FROM broadcaster_tokens').get();

/** Twitch, with the sign-in's tokens named by `suffix` so an old grant and a new one can be told apart. */
const twitch = (suffix: string) => (call: FetchCall): Response => {
  if (call.url.startsWith('https://id.twitch.tv/oauth2/token'))
    return Response.json({ access_token: `access-${suffix}`, refresh_token: `refresh-${suffix}`, expires_in: 14400 });
  if (call.url.startsWith('https://api.twitch.tv/helix/users'))
    return Response.json({ data: [{ id: '4242', login: 'cmdr', display_name: 'Cmdr' }] });
  return new Response(null, { status: 200 });
};

/** Holds the first call matching `match` until `answer` is opened; everything else is Twitch as normal. */
function holdFirst(world: TestWorld, match: (call: FetchCall) => boolean, suffix = 'new') {
  const entered = gate();
  const answer = gate<Response>();
  let held = false;
  world.onFetch((call) => {
    if (held || !match(call)) return twitch(suffix)(call);
    held = true;
    entered.open();
    return answer.promise;
  });
  return { entered: entered.promise, answer: answer.open };
}

async function initialState(world: TestWorld, channelId: string): Promise<unknown> {
  const response = await world.request(`/api/initial-state/${channelId}`);
  return response.status === 200 ? response.json() : null;
}

async function publish(world: TestWorld, token: string, state: unknown): Promise<void> {
  world.clock.advance(5_000); // past the publish limit's window
  expect((await world.request('/api/update-state', postState(token, state))).status).toBe(200);
}

describe('a refresh of an old grant that finishes after a new sign-in', () => {
  it.each([
    ['success', () => Response.json({ access_token: 'stale-access', refresh_token: 'stale-refresh', expires_in: 14400 })],
    ['rejection', () => new Response('{"message":"Invalid refresh token"}', { status: 400 })],
  ])('changes nothing on %s', async (_name, answer) => {
    const world = makeWorld();
    world.onFetch(twitch('old'));
    await world.login();
    world.clock.advance(4 * 3_600_000);
    vi.spyOn(console, 'warn').mockImplementation(() => {});

    const refresh = holdFirst(world, isRefresh);
    const run = runScheduled(world.env, CRON_REFRESH, world.clock.now);
    await refresh.entered;
    const { token } = await world.login();
    const before = grantRow(world);

    refresh.answer(answer());
    await run;

    expect(grantRow(world)).toEqual(before);
    await publish(world, token, NEW);
  });

  it('changes nothing when the old grant turns out to be undecryptable', async () => {
    const world = makeWorld();
    await world.login({ twitchUserId: '1' });
    world.clock.advance(1_000);
    await world.login({ twitchUserId: '2' });
    world.sqlite.exec("UPDATE broadcaster_tokens SET twitch_refresh_token = 'v1.AAAA.AAAA' WHERE channel_id = '2'");
    world.clock.advance(4 * 3_600_000);
    vi.spyOn(console, 'warn').mockImplementation(() => {});

    // The run has read both grants and is waiting on Twitch for channel 1 when channel 2 signs in again.
    const refresh = holdFirst(world, isRefresh);
    const run = runScheduled(world.env, CRON_REFRESH, world.clock.now);
    await refresh.entered;
    const { token } = await world.login({ twitchUserId: '2' });
    refresh.answer(Response.json({ access_token: 'a', refresh_token: 'r', expires_in: 14400 }));
    await run;

    await publish(world, token, NEW);
  });

  it('does not invalidate a grant that an overlapping run already refreshed', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    world.clock.advance(4 * 3_600_000);
    vi.spyOn(console, 'warn').mockImplementation(() => {});

    const refresh = holdFirst(world, isRefresh);
    const slow = runScheduled(world.env, CRON_REFRESH, world.clock.now);
    await refresh.entered;
    await runScheduled(world.env, CRON_REFRESH, world.clock.now);
    refresh.answer(new Response('{"message":"Invalid refresh token"}', { status: 400 })); // already rotated
    await slow;

    await publish(world, token, NEW);
  });
});

describe('an operation of a retired sign-in that finishes after a new publish', () => {
  it('a publish leaves the new card stored and on viewers’ screens', async () => {
    const world = makeWorld();
    const { token: old, channelId } = await world.login();
    const send = holdFirst(world, isPubSub);
    const stale = world.request('/api/update-state', postState(old, OLD));
    await send.entered;

    const { token } = await world.login();
    await publish(world, token, NEW);
    send.answer(new Response(null, { status: 204 }));

    expect((await stale).status).toBe(401);
    expect(await initialState(world, channelId)).toEqual(NEW);
    expect(lastMessage(world)).toEqual(NEW);
  });

  it.each([
    ['sign-out', '/oauth/revoke', 'POST'],
    ['clear', '/api/update-state', 'DELETE'],
  ])('a %s leaves the new card stored and on viewers’ screens', async (_name, path, method) => {
    const world = makeWorld();
    const { token: old, channelId } = await world.login();
    await publish(world, old, OLD);
    const send = holdFirst(world, isPubSub);
    const stale = world.request(path, { method, headers: bearer(old) });
    await send.entered;

    const { token } = await world.login();
    await publish(world, token, NEW);
    send.answer(new Response(null, { status: 204 }));
    await stale;

    expect(await initialState(world, channelId)).toEqual(NEW);
    expect(lastMessage(world)).toEqual(NEW);
  });

  it('an old publish cannot store its card once the new sign-in exists', async () => {
    const world = makeWorld();
    const { token: old, channelId } = await world.login();
    // The sign-in lands while the old request is reading its body, after it was authenticated.
    const reading = gate();
    const body = gate<string>();
    const stream = new ReadableStream<Uint8Array>({
      async pull(controller) {
        reading.open();
        controller.enqueue(new TextEncoder().encode(await body.promise));
        controller.close();
      },
    }, { highWaterMark: 0 });
    const stale = world.request('/api/update-state', { method: 'POST', headers: bearer(old), body: stream, duplex: 'half' } as RequestInit);
    await reading.promise;
    await world.login();
    body.open(JSON.stringify({ state: OLD }));

    expect((await stale).status).toBe(401);
    expect(await initialState(world, channelId)).toBeNull();
    expect(pubsubCalls(world)).toHaveLength(0);
  });
});

describe('a clear and a publish of the same sign-in', () => {
  it('viewers end on the newer card when the clear’s offline message arrives late', async () => {
    const world = makeWorld();
    const { token, channelId } = await world.login();
    await publish(world, token, OLD);
    const send = holdFirst(world, isPubSub);
    const clear = world.request('/api/update-state', { method: 'DELETE', headers: bearer(token) });
    await send.entered;
    await publish(world, token, NEW);
    send.answer(new Response(null, { status: 204 }));

    expect((await clear).status).toBe(204);
    expect(await initialState(world, channelId)).toEqual(NEW);
    expect(lastMessage(world)).toEqual(NEW);
  });

  it.each([
    ['clear', '/api/update-state', 'DELETE'],
    ['sign-out', '/oauth/revoke', 'POST'],
  ])('viewers end offline when the card’s message arrives after a %s', async (_name, path, method) => {
    const world = makeWorld();
    const { token, channelId } = await world.login();
    const send = holdFirst(world, isPubSub);
    const late = world.request('/api/update-state', postState(token, OLD));
    await send.entered;
    expect((await world.request(path, { method, headers: bearer(token) })).ok).toBe(true);
    send.answer(new Response(null, { status: 204 }));
    await late;

    expect(await initialState(world, channelId)).toBeNull();
    expect(lastMessage(world)).toEqual(OFFLINE);
  });
});

describe('signing in again', () => {
  it('takes down the card of the sign-in it replaces, whose own clear can no longer be accepted', async () => {
    const world = makeWorld();
    const { token: old, channelId } = await world.login();
    await publish(world, old, OLD);
    await world.login();

    expect(await initialState(world, channelId)).toBeNull();
    expect(lastMessage(world)).toEqual(OFFLINE);
    // This 401 is what lets the desktop app drop a clear it still had queued for the old sign-in.
    expect((await world.request('/api/update-state', { method: 'DELETE', headers: bearer(old) })).status).toBe(401);
  });

  it('sends viewers nothing when no card was up', async () => {
    const world = makeWorld();
    await world.login();
    await world.login();
    expect(pubsubCalls(world)).toHaveLength(0);
  });
});
