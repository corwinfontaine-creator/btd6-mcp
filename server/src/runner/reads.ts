/** Text for the read tools' lens data (observe routes). */
import { num, pos, spaced, standing } from './words.js';

type Rec = Record<string, unknown>;

const PATHS = ['top', 'middle', 'bottom'];

function rec(v: unknown): Rec {
  return v && typeof v === 'object' && !Array.isArray(v) ? (v as Rec) : {};
}

function arr(v: unknown): Rec[] {
  return Array.isArray(v) ? (v as Rec[]) : [];
}

/** The wording of a taken Tier 5, the same as Core's TierFiveRule.Taken (the upgrade_tower refusal). */
export function tier5Taken(tier5Name: string, towerTypeName: string, heldBy: number): string {
  return `only one ${tier5Name} per Match: ${towerTypeName} #${heldBy} has it`;
}

function tower(data: Rec): string[] {
  const t = rec(data.tower);
  if (!t.id) return ['No such Tower.'];
  const parts = [`${spaced(String(t.type))} #${t.id} ${standing(t)} at ${pos(rec(t.at) as { x: number; y: number })}.`];
  const options = (Array.isArray(t.targetingOptions) ? t.targetingOptions : []).map(String);
  parts.push(`Targeting ${t.targeting}${options.length > 0 ? ` (options: ${options.join(', ')})` : ''}${t.canTargetPoint ? '; takes a target point' : ''}.`);
  parts.push(`Sell ${num(Number(t.sell ?? 0))}.`);
  const paths = arr(t.paths).map((p) => {
    const name = PATHS[Number(p.path)] ?? `path ${p.path}`;
    if (p.nextPrice === undefined || p.nextPrice === null) return `${name} ${p.tier} (max)`;
    const label = p.nextName ? ` '${p.nextName}'` : '';
    // One Tier 5 per Upgrade Path per Tower Type per Match: name the Tower that holds it.
    const why =
      p.reason === 'tier5_taken' && p.heldBy !== undefined && p.heldBy !== null
        ? `tier5_taken: ${tier5Taken(String(p.nextName ?? `${name} Tier 5`), spaced(String(t.type)), Number(p.heldBy))}`
        : (p.reason ?? 'blocked');
    return `${name} ${p.tier} → ${Number(p.tier) + 1}${label} ${num(Number(p.nextPrice))}${p.allowed ? '' : ` (${why})`}`;
  });
  // A Hero has no Upgrade Paths, whatever the lens sends.
  if (paths.length > 0 && typeof t.level !== 'number') parts.push(`Upgrades: ${paths.join('; ')}.`);
  const abilities = arr(t.abilities).map(
    (a) => `${a.name ?? a.id} ${a.ready ? 'ready' : `in ${num(Number(a.cooldownRemainingSec ?? 0))} s`}${abilityTarget(a)}`,
  );
  parts.push(abilities.length > 0 ? `Abilities: ${abilities.join('; ')}.` : 'No Abilities.');
  const paragon = rec(t.paragon);
  if (paragon.degree) parts.push(`Paragon degree ${paragon.degree}.`);
  else if (paragon.available) parts.push(`Paragon available for ${num(Number(paragon.price ?? 0))}.`);
  const hero = rec(data.hero);
  if (hero.towerId === t.id) {
    parts.push(`Hero Level ${hero.level}${hero.levelUpPrice ? `, next level ${num(Number(hero.levelUpPrice))}` : ''}.`);
    const panel = arr(hero.panel).map(
      (c) => `${c.id} (${c.kind}: ${c.label}${c.price !== undefined && c.price !== null ? `, ${num(Number(c.price))}` : ''}${c.available ? '' : `, unavailable: ${c.reason ?? '?'}`})`,
    );
    if (panel.length > 0) parts.push(`Hero Panel: ${panel.join('; ')}.`);
  }
  return parts;
}

function towerTypes(data: Rec, args: Rec): string[] {
  const includeLocked = args.includeLocked !== false;
  const types = arr(data.tower_types ?? data.towerTypes).filter((t) => includeLocked || !t.locked);
  const line = (t: Rec) => `${t.name} (${t.id})${t.cost !== undefined && t.cost !== null ? ` ${num(Number(t.cost))}` : ''}${t.locked ? ' [locked]' : ''}`;
  const towers = types.filter((t) => t.kind !== 'hero').map(line);
  const heroes = types.filter((t) => t.kind === 'hero').map(line);
  return [`Tower Types: ${towers.join(', ') || 'none'}.`, `Heroes: ${heroes.join(', ') || 'none'}.`];
}

function simplifyPoints(points: unknown): Array<{ x: number; y: number }> {
  const out: Array<{ x: number; y: number }> = [];
  for (const p of arr(points)) {
    const q = { x: Math.round(Number(p.x)), y: Math.round(Number(p.y)) };
    const last = out.at(-1);
    if (!last || last.x !== q.x || last.y !== q.y) out.push(q);
  }
  return out;
}

export function mapData(data: Rec, args: Rec): Rec {
  const map = rec(data.map);
  if (!args.simplify) return map;
  return {
    ...map,
    areas: arr(map.areas).map((a) => ({ ...a, polygon: simplifyPoints(a.polygon) })),
    tracks: arr(map.tracks).map((t) => ({ ...t, points: simplifyPoints(t.points) })),
  };
}

function mapText(data: Rec, args: Rec): string[] {
  if (!data.map || typeof data.map !== 'object') return ['No Map data: get_map works in a Match.'];
  const map = mapData(data, args);
  const areas = arr(map.areas);
  const counts = new Map<string, number>();
  for (const a of areas) counts.set(String(a.kind), (counts.get(String(a.kind)) ?? 0) + 1);
  const summary = [...counts].map(([k, c]) => `${c} ${k}`).join(', ');
  return [
    `Map ${String(map.name ?? map.id ?? '?')}: ${areas.length} Placement Areas (${summary || 'none'}), ${arr(map.tracks).length} Track(s). World Positions:`,
    JSON.stringify({ areas: map.areas, tracks: map.tracks }),
  ];
}

function profile(data: Rec, args: Rec): string[] {
  const p = rec(data.profile);
  const inv = rec(data.inventory);
  const sections = Array.isArray(args.sections) ? (args.sections as string[]) : ['currency', 'knowledge', 'unlocks', 'inventory'];
  const parts: string[] = [];
  if (sections.includes('currency')) {
    parts.push(`Monkey Money ${num(Number(p.monkeyMoney ?? 0))}, Knowledge Points ${num(Number(p.knowledgePoints ?? 0))}${p.xp !== undefined && p.xp !== null ? `, XP ${num(Number(p.xp))}` : ''}.`);
  }
  if (sections.includes('knowledge')) {
    const owned = (Array.isArray(p.ownedKnowledge) ? p.ownedKnowledge : []).map(String);
    parts.push(`Monkey Knowledge owned: ${owned.length > 0 ? owned.map(spaced).join(', ') : 'none'}.`);
  }
  if (sections.includes('unlocks')) {
    const towers = (Array.isArray(p.unlockedTowers) ? p.unlockedTowers : []).map(String);
    const heroes = (Array.isArray(p.unlockedHeroes) ? p.unlockedHeroes : []).map(String);
    parts.push(`Unlocked Tower Types: ${towers.map(spaced).join(', ') || 'none'}. Unlocked Heroes: ${heroes.map(spaced).join(', ') || 'none'}.`);
    if (typeof p.selectedHero === 'string' && p.selectedHero) parts.push(`Selected Hero: ${spaced(p.selectedHero)}.`);
  }
  if (sections.includes('inventory')) {
    const powers = arr(inv.powers).map((x) => `${spaced(String(x.id))} ×${x.count}`);
    const instas = arr(inv.instaMonkeys).map((x) => `${spaced(String(x.towerType))} ${x.tiers} ×${x.count}`);
    parts.push(`Powers: ${powers.join(', ') || 'none'}. Insta Monkeys: ${instas.join(', ') || 'none'}.`);
  }
  if (p.accountFlagged) parts.push('The account is flagged by Ninja Kiwi.');
  return parts;
}

function ui(data: Rec): string[] {
  const view = rec(data.ui);
  const buttons = arr(view.buttons).map((b) => `${b.path}${b.text ? ` "${b.text}"` : ''}${b.interactable ? '' : ' (disabled)'}`);
  return [`Buttons${view.path ? ` under ${view.path}` : ''}: ${buttons.length}.`, ...buttons];
}

/** Lead text for an observe tool; get_match has none (its report is the Turn Report). */
export function readLead(tool: string, data: Rec, args: Rec): string[] {
  switch (tool) {
    case 'get_tower':
      return tower(data);
    case 'list_tower_types':
      return towerTypes(data, args);
    case 'get_map':
      return mapText(data, args);
    case 'get_profile':
      return profile(data, args);
    case 'ui_inspect':
      return ui(data);
    default:
      return [];
  }
}

/**
 * What an Ability needs after the press (its Ability Target), as get_tower says it, and what
 * use_ability takes for it. The mod says when it cannot use one in this game build (`unsupported`,
 * with why): which capability applies depends on the game's input class, which only the mod maps.
 */
function abilityTarget(a: Record<string, unknown>): string {
  const why = typeof a.unsupported === 'string' ? a.unsupported : undefined;
  const notYet = (needs: string) => ` (${needs}, which this game build does not support yet${why ? `: ${why}` : ''})`;
  const valid = Array.isArray(a.validTargets) ? a.validTargets.map((id) => `#${id}`) : [];
  const oneOf = valid.length > 0 ? `, one of ${valid.join(', ')}` : '';
  switch (a.target) {
    case 'tower':
      if (why) return notYet('needs a Tower');
      return ` (needs a Tower: pass onTower${oneOf})`;
    case 'position':
      if (why) return notYet('needs a position');
      return ' (needs a position: pass at)';
    case 'tower_then_position':
      if (why) return notYet('needs a Tower then a position');
      return ` (needs a Tower then a position: pass onTower${oneOf}, and at)`;
    case 'other':
      return why ? ` (use_ability cannot use it: ${why})` : ' (needs a target use_ability does not support yet)';
    default:
      return '';
  }
}
