/**
 * Design §4 (b) buying Monkey Knowledge in two phases, and (c) an Action
 * attempted in a race. Texts are the design's.
 */
import { afterEach, describe, expect, it } from 'vitest';
import { FakeBridge } from './support/FakeBridge.js';
import { error, inMatch, onScreen } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

let h: Harness;
let fake: FakeBridge;
afterEach(async () => {
  await h?.close();
  fake?.assertDone();
});

const RACE = { map: 'MonkeyMeadow', difficulty: 'Medium', mode: 'Race', flaggable: true, eventName: 'Bloon Sprint' };

describe('example (b): buy a Monkey Knowledge item', () => {
  const item = { kind: 'monkey_knowledge', id: 'More Cash' };
  const quote = { quoteId: 'q7', item: 'MoreCash', price: 1, currency: 'KnowledgePoints', balance: 4, balanceAfter: 3, expiresInSec: 120 };

  it('quotes first, buying nothing, then buys with the quote id', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });

    fake.expect({
      endpoint: 'run',
      body: { plan: 'purchase', args: { item }, confirm: false },
      reply: onScreen('monkey_knowledge', { error: error('confirmation_required', 'Confirm the purchase.', { quote }) }),
    });
    const first = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: false } });
    expect(textOf(first)).toBe(
      "Monkey Knowledge 'More Cash' costs 1 Knowledge Point (you have 4, after: 3). Nothing bought. Call purchase again with confirm: true, quoteId: q7 within 120 s.",
    );
    expect(first.isError).toBeFalsy();
    expect(first.structuredContent).toMatchObject({ ok: false, error: { code: 'confirmation_required', details: { quote } } });
    // The quoteId is a run option, not a Plan arg.
    expect(fake.calls.at(-1)?.body.args).toEqual({ item });

    fake.expect({
      endpoint: 'run',
      body: { plan: 'purchase', args: { item }, confirm: true, quoteId: 'q7' },
      reply: onScreen('monkey_knowledge', {
        result: { item: 'MoreCash', spent: 1, currency: 'KnowledgePoints', balanceBefore: 4, balanceAfter: 3, owned: true },
      }),
    });
    const second = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: true, quoteId: 'q7' } });
    expect(second.isError).toBeFalsy();
    expect(textOf(second)).toBe("Bought Monkey Knowledge 'More Cash' for 1 Knowledge Point. Balance 4 → 3.");
  });

  it('reports a moved price with the fresh quote and buys nothing', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const fresh = { ...quote, quoteId: 'q8', price: 2, balanceAfter: 2 };
    fake.expect({
      endpoint: 'run',
      body: { plan: 'purchase', confirm: true, quoteId: 'q7' },
      reply: onScreen('monkey_knowledge', { error: error('price_changed', 'The price changed.', { quote: fresh }) }),
    });
    const result = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: true, quoteId: 'q7' } });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toBe(
      "The price changed. Monkey Knowledge 'More Cash' costs 2 Knowledge Points (you have 4, after: 2). Nothing bought. Tell the user the new price; if they agree, call purchase with confirm: true, quoteId: q8 within 120 s.",
    );
  });

  it('from inside a Match points to quit_to_menu', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    fake.expect({
      endpoint: 'run',
      body: { plan: 'purchase' },
      reply: inMatch({ error: error('wrong_screen', 'purchase needs a menu.', { expected: ['main_menu'], actual: 'in_match', suggest: 'quit_to_menu' }) }),
    });
    const result = await h.client.callTool({ name: 'purchase', arguments: { item, confirm: false } });
    expect(result.isError).toBe(true);
    expect(textOf(result)).toBe('Board: round 6, lives 1, cash 650. You are in a Match. Call quit_to_menu first.');
  });
});

describe('example (c): an Action attempted in a race', () => {
  it('get_status says Actions are not allowed, and place_tower is refused with the board', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const raceBoard = { round: 14, lives: 87, cash: 2310, lastRound: 40 };

    fake.expect({ endpoint: 'observe', body: { lenses: ['screen'] }, reply: inMatch({ mode: RACE, board: raceBoard, matchId: 'm-race' }) });
    const status = await h.client.callTool({ name: 'get_status', arguments: {} });
    expect(textOf(status)).toBe("In a Match: race 'Bloon Sprint'. Actions are NOT allowed (Flaggable Mode). Reads work.");
    expect(status.structuredContent).toMatchObject({ ok: true, screen: 'in_match', actionsAllowed: false });

    fake.expect({
      endpoint: 'run',
      body: { plan: 'place_tower', args: { towerType: 'Ninja Monkey', at: { x: 10, y: -30 } } },
      reply: inMatch({
        mode: RACE,
        matchId: 'm-race',
        board: raceBoard,
        error: error('refused_flaggable_mode', 'Actions are refused in Flaggable Modes.', { mode: 'Race', readsAllowed: true }),
      }),
    });
    const refused = await h.client.callTool({ name: 'place_tower', arguments: { towerType: 'Ninja Monkey', at: { x: 10, y: -30 } } });
    expect(refused.isError).toBe(true);
    expect(textOf(refused)).toBe(
      'Refused: this is a race, a Flaggable Mode. Ninja Kiwi flags accounts that use a modded client here, so btd6-mcp only reads. Board: round 14, lives 87, cash 2,310. get_match and screenshot still work.',
    );
  });

  it('get_status on a menu warns about a game newer than the mod and lists degraded capabilities', async () => {
    fake = new FakeBridge({
      hello: { game: '59.0', worksOn: '58.2', capabilities: { 'lens.hero': 'ok', 'prim.Prime.shop_item': { degraded: 'InputManager.PrimeTowerShopItem not found' } } },
    });
    h = await connect({ bridge: fake });
    fake.expect({ endpoint: 'observe', body: { lenses: ['screen'] }, reply: onScreen('main_menu') });
    const status = await h.client.callTool({ name: 'get_status', arguments: {} });
    expect(textOf(status)).toBe(
      'On the main menu. The mod targets 58.2, the game is 59.0. Degraded: prim.Prime.shop_item (InputManager.PrimeTowerShopItem not found).',
    );
  });

  it('get_status says when try-unproven has switched on Ability Targets not yet proven live', async () => {
    fake = new FakeBridge({ hello: { tryUnproven: true } });
    h = await connect({ bridge: fake });
    fake.expect({ endpoint: 'observe', body: { lenses: ['screen'] }, reply: onScreen('main_menu') });
    const status = await h.client.callTool({ name: 'get_status', arguments: {} });
    expect(textOf(status)).toBe(
      'On the main menu. try-unproven is on: Ability Targets and Power input classes not yet proven live are switched on for a live conformance run; delete <game>/UserData/btd6-mcp/try-unproven and restart the game to switch them off.',
    );
    expect((status.structuredContent as { tryUnproven?: boolean }).tryUnproven).toBe(true);
  });
});

describe('continue_after_defeat: the other Purchase tool', () => {
  it('quotes the Monkey Money continue first, with the board of the lost Match', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const quote = { quoteId: 'q2', item: 'DefeatContinue', price: 65, currency: 'MonkeyMoney', balance: 400, balanceAfter: 335, expiresInSec: 120 };
    const lost = { ...inMatch({ board: { round: 40, lives: 0, cash: 120 }, error: error('confirmation_required', 'Confirm the purchase.', { quote }) }) };
    (lost.screen as Record<string, unknown>).id = 'defeat';
    fake.expect({ endpoint: 'run', body: { plan: 'defeat_continue', args: {}, confirm: false }, reply: lost });
    const result = await h.client.callTool({ name: 'continue_after_defeat', arguments: { confirm: false } });
    expect(result.isError).toBeFalsy();
    expect(textOf(result)).toBe(
      'Continuing after defeat costs 65 Monkey Money (you have 400, after: 335). Nothing bought. Board: round 40, lives 0, cash 120. Call continue_after_defeat again with confirm: true, quoteId: q2 within 120 s.',
    );
  });
});
