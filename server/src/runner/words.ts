/** Small text helpers shared by Narrator and NextStep. */
import type { WorldPosition } from '../protocol/types.js';

/** "DartMonkey" → "Dart Monkey", "MoreCash" → "More Cash", "CHIMPS" stays, "main_menu" → "main menu". */
export function spaced(id: string): string {
  return id
    .replace(/_/g, ' ')
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .trim();
}

/**
 * Where a Tower stands: its Tiers ("2-0-4"), or for the Hero its Hero Level ("level 17").
 * A Hero has no Tiers or Upgrade Paths (GLOSSARY).
 */
export function standing(t: { tiers?: unknown; level?: unknown }): string {
  return typeof t.level === 'number' ? `level ${t.level}` : String(t.tiers);
}

/** 2310 → "2,310"; at most two decimals. */
export function num(n: number): string {
  return n.toLocaleString('en-US', { maximumFractionDigits: 2 });
}

export function pos(p: WorldPosition | { x: number; y: number }): string {
  return `(${num(p.x)}, ${num(p.y)})`;
}

export const PATH_NAMES = ['top', 'mid', 'bottom'] as const;

export function article(word: string): string {
  return /^[aeiou]/i.test(word) ? `an ${word}` : `a ${word}`;
}

const SCREEN_PLACES: Record<string, string> = {
  title: 'on the title Screen',
  main_menu: 'on the main menu',
  map_select: 'on the map select Screen',
  difficulty_select: 'on the difficulty select Screen',
  mode_select: 'on the mode select Screen',
  hero_select: 'on the hero select Screen',
  monkey_knowledge: 'on the Monkey Knowledge Screen',
  store: 'in the store',
  other_menu: 'on a menu',
  loading: 'on the loading Screen',
  in_match: 'in a Match',
  victory: 'on the victory Screen',
  defeat: 'on the defeat Screen',
};

/** "on the main menu", "in a Match", ... */
export function place(screenId: string): string {
  return SCREEN_PLACES[screenId] ?? `on the ${spaced(screenId)} Screen`;
}

export function capitalize(s: string): string {
  return s.charAt(0).toUpperCase() + s.slice(1);
}

const CURRENCIES: Record<string, [string, string]> = {
  KnowledgePoints: ['Knowledge Point', 'Knowledge Points'],
  MonkeyMoney: ['Monkey Money', 'Monkey Money'],
  TowerXp: ['XP', 'XP'],
};

export function currency(code: string, amount: number): string {
  const names = CURRENCIES[code] ?? [spaced(code), spaced(code)];
  return `${num(amount)} ${amount === 1 ? names[0] : names[1]}`;
}

export const PURCHASE_KINDS: Record<string, string> = {
  monkey_knowledge: 'Monkey Knowledge',
  hero: 'Hero',
  upgrade: 'Upgrade',
  tower_type: 'Tower Type',
  power: 'Power',
  insta_monkey: 'Insta Monkey pack',
};
