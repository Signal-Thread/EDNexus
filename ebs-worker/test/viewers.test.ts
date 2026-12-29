import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import * as scheduled from '../src/scheduled';
import { CRON_PRUNE, CRON_VIEWERS, runScheduled } from '../src/scheduled';
import { bearer, gate, makeWorld, postState, type FetchCall, type TestWorld } from './helpers';

// What viewers already watching end up with when a PubSub send fails, is never answered, or dies with its Worker.
// tests/EDNexus.Ebs.Tests/ViewerSyncTests.cs asserts the same outcomes for the ASP.NET service.

beforeEach(() => {
  vi.spyOn(console, 'warn').mockImplementation(() => {});
  vi.spyOn(console, 'error').mockImplementation(() => {});
});
afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

const OFFLINE = { v: 1, offline: true };
const OLD = { v: 1, headline: 'old' };
const NEW = { v: 1, headline: 'new' };
const MINUTE = 60_000;

const ok = () => new Response(null, { status: 204 });
const down = () => new Response('', { status: 503 });
const timeout = (): Response => {
  throw new DOMException('The operation timed out.', 'TimeoutError');
};

type Answer = () => Response | Promise<Response>;

/** Twitch PubSub that answers sends from `next` in turn (then happily), and knows what reached viewers. */
function fakePubSub(world: TestWorld) {
  const delivered: { channel: string; message: unknown }[] = [];
  const next: Answer[] = [];
  let sends = 0;
  world.onFetch(async (call: FetchCall) => {
    if (call.url.startsWith('https://id.twitch.tv/oauth2/token'))
      return Response.json({ access_token: 'tw-access', refresh_token: 'tw-refresh', expires_in: 14400 });
    if (call.url.startsWith('https://api.twitch.tv/helix/users')) return Response.json({ data: [{ id: '4242', login: 'cmdr', display_name: 'Cmdr' }] });
    if (!call.url.startsWith('https://api.twitch.tv/helix/extensions/pubsub')) return new Response(null, { status: 200 });
    sends++;
    const response = await (next.shift() ?? ok)();
    const body = JSON.parse(call.body);
    if (response.ok) delivered.push({ channel: body.broadcaster_id, message: JSON.parse(body.message) });
    return response;
  });
  return {
    next,
    sends: () => sends,
    delivered,
    showing: () => delivered.at(-1)?.message,
    /** Holds the next send open; the returned function answers it. */
    hold() {
      const entered = gate();
      const answer = gate<Answer>();
      next.push(async () => {
        entered.open();
        return (await answer.promise)();
      });
      return { entered: entered.promise, answer: answer.open };
    },
  };
}

const tick = (world: TestWorld) => runScheduled(world.env, CRON_VIEWERS, world.clock.now);
const clear = (world: TestWorld, token: string) => world.request('/api/update-state', { method: 'DELETE', headers: bearer(token) });
const signOut = (world: TestWorld, token: string) => world.request('/oauth/revoke', { method: 'POST', headers: bearer(token) });
async function publish(world: TestWorld, token: string, state: unknown): Promise<Response> {
  world.clock.advance(5_000); // past the publish limit's window
  return world.request('/api/update-state', postState(token, state));
}

/** Nothing is left to do: later runs send nothing. */
async function expectSettled(world: TestWorld, twitch: ReturnType<typeof fakePubSub>) {
  const before = twitch.sends();
  world.clock.advance(2 * 3_600_000);
  await tick(world);
  expect(twitch.sends()).toBe(before);
}

describe('an old publish delivered after a clear or sign-out, whose correction fails', () => {
  it.each([
    ['clear', 'a 5xx', clear, 204, down, 502],
    ['clear', 'a timeout', clear, 204, timeout, 502],
    ['sign-out', 'a 5xx', signOut, 200, down, 401],
    ['sign-out', 'a timeout', signOut, 200, timeout, 401],
  ] as const)('%s, %s: viewers are told offline later, without any token', async (_n, _f, takeDown, takenDown, failure, publishStatus) => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    const send = twitch.hold();
    const late = publish(world, token, OLD);
    await send.entered;

    expect((await takeDown(world, token)).status).toBe(takenDown);
    twitch.next.push(failure);
    send.answer(ok);
    expect((await late).status).toBe(publishStatus); // what viewers were left with, not how its first send went
    expect(twitch.showing()).toEqual(OLD);

    world.clock.advance(2 * MINUTE);
    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
    await expectSettled(world, twitch);
  });
});

describe('an offline message that nobody is left to retry', () => {
  it.each([
    ['a sign-out', (world: TestWorld, token: string) => signOut(world, token)],
    ['a sign-in that replaces the card', (world: TestWorld) => world.login()],
  ])('is sent later when the first attempt of %s fails', async (_n, end) => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    await publish(world, token, OLD);
    twitch.next.push(down);
    await end(world, token);
    expect(twitch.showing()).toEqual(OLD);

    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
    await expectSettled(world, twitch);
  });

  it('is sent later when the Worker dies during the send', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    await publish(world, token, OLD);
    const dead = twitch.hold(); // never answered
    void signOut(world, token);
    await dead.entered;

    await tick(world); // it may still be running, so it is left alone
    expect(twitch.sends()).toBe(2);
    world.clock.advance(2 * MINUTE);
    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
  });

  it('is sent when a card expires, as the app that could clear it is gone', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    await publish(world, token, OLD);
    world.clock.advance(25 * 3_600_000);
    await runScheduled(world.env, CRON_PRUNE, world.clock.now);
    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
    await expectSettled(world, twitch);
  });

  it('is sent when a card is found with no sign-in behind it', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    const send = twitch.hold();
    const late = publish(world, token, OLD);
    await send.entered;
    world.sqlite.exec('DELETE FROM broadcaster_tokens');
    twitch.next.push(down);
    send.answer(ok);
    expect((await late).status).toBe(401);

    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
  });
});

describe('what an operation may consider settled', () => {
  it('a confirmed clear does not settle an older publish that dies before it can look again', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    const send = twitch.hold();
    void publish(world, token, OLD);
    await send.entered;
    expect((await clear(world, token)).status).toBe(204);
    twitch.delivered.push({ channel: '4242', message: OLD }); // Twitch delivers it, its Worker never hears

    world.clock.advance(2 * MINUTE);
    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
  });

  it('a confirmed clear does not settle a publish that timed out, which Twitch may still deliver', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    twitch.next.push(timeout);
    expect((await publish(world, token, OLD)).status).toBe(502);
    expect((await clear(world, token)).status).toBe(204);
    twitch.delivered.push({ channel: '4242', message: OLD });

    world.clock.advance(2 * MINUTE);
    await tick(world);
    expect(twitch.showing()).toEqual(OFFLINE);
  });

  it('a later publish settles an earlier failure that is over', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    twitch.next.push(down);
    expect((await clear(world, token)).status).toBe(502);
    expect((await publish(world, token, NEW)).status).toBe(200);
    await expectSettled(world, twitch);
  });

  it('a channel that keeps changing stays recorded until a send of the current state is confirmed', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    for (let i = 0; i < 3; i++)
      twitch.next.push(() => {
        world.sqlite.exec(`UPDATE channel_state SET state_json = '{"v":1,"headline":"${i}"}'`);
        return ok();
      });
    expect((await publish(world, token, OLD)).status).toBe(502);

    await tick(world);
    expect(twitch.showing()).toEqual({ v: 1, headline: '2' });
    await expectSettled(world, twitch);
  });

  it('a failed clear overtaken by a newer publish is not worth a retry, which would take the new card down', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    await publish(world, token, OLD);
    const send = twitch.hold();
    const cleared = clear(world, token);
    await send.entered;
    await publish(world, token, NEW);
    twitch.next.push(down);
    send.answer(ok);
    expect((await cleared).status).toBe(204);
    expect(twitch.showing()).toEqual(OFFLINE);

    await tick(world);
    expect(twitch.showing()).toEqual(NEW);
  });
});

describe('the reconciling cron', () => {
  /** A signed-out channel whose viewers still have the old card. */
  async function stuck() {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    await publish(world, token, OLD);
    twitch.next.push(down);
    await signOut(world, token);
    return { world, twitch };
  }

  it('corrects itself when a new card is published while its own message is on the way', async () => {
    const { world, twitch } = await stuck();
    const send = twitch.hold();
    const run = tick(world);
    await send.entered;
    const { token } = await world.login();
    expect((await publish(world, token, NEW)).status).toBe(200);
    send.answer(ok);
    await run;
    expect(twitch.showing()).toEqual(NEW);
    await expectSettled(world, twitch);
  });

  it('does not send twice when two runs overlap', async () => {
    const { world, twitch } = await stuck();
    const send = twitch.hold();
    const run = tick(world);
    await send.entered;
    const before = twitch.sends();
    await tick(world);
    expect(twitch.sends()).toBe(before);
    send.answer(ok);
    await run;
  });

  it('backs off, then gives up after a day and reports it', async () => {
    const { world, twitch } = await stuck();
    const start = twitch.sends();
    for (let minute = 0; minute < 25 * 60; minute++) {
      if (twitch.next.length === 0) twitch.next.push(down);
      await tick(world);
      world.clock.advance(MINUTE);
      if (minute === 9) expect(twitch.sends() - start).toBeLessThanOrEqual(5);
    }
    const sent = twitch.sends() - start;
    expect(sent).toBeGreaterThan(20);
    expect(sent).toBeLessThan(40);
    expect(console.error).toHaveBeenCalledWith(expect.stringContaining('PubSub: reconcile viewers failed (channel 4242'), expect.anything());
    expect(world.sqlite.prepare('SELECT COUNT(*) AS n FROM viewer_sync').get()).toEqual({ n: 0 });
  });

  it('does a bounded number of channels a run, longest waiting first, and one failing does not stop the rest', async () => {
    const world = makeWorld();
    const twitch = fakePubSub(world);
    const at = world.clock.now().toISOString().slice(0, -5);
    for (let i = 10; i < 22; i++) world.sqlite.exec(`INSERT INTO viewer_sync VALUES ('${i}', 'op', '${at}.000Z', 0, '${at}.000Z', '${at.slice(0, -8)}00:00:${i}.000Z')`);
    twitch.next.push(timeout);
    await tick(world);
    expect(twitch.sends()).toBe(10);
    expect(twitch.delivered.map((d) => d.channel)).toEqual(['11', '12', '13', '14', '15', '16', '17', '18', '19']);
    await tick(world);
    expect(twitch.sends()).toBe(12);
  });

  it('sends nothing when nothing is owed', async () => {
    const world = makeWorld();
    const { token } = await world.login();
    const twitch = fakePubSub(world);
    await publish(world, token, NEW);
    await expectSettled(world, twitch);
  });

  it('is registered, like every other job, in the config that is deployed', () => {
    const template = readFileSync(join(dirname(fileURLToPath(import.meta.url)), '../wrangler.example.jsonc'), 'utf8');
    const crons = JSON.parse(/"crons": (\[.*?\])/.exec(template)![1]!);
    const jobs = Object.entries(scheduled).filter(([name]) => name.startsWith('CRON_')).map(([, cron]) => cron);
    expect([...crons].sort()).toEqual([...jobs].sort());
    expect(jobs).toHaveLength(4);
  });
});
