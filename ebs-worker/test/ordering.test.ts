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
