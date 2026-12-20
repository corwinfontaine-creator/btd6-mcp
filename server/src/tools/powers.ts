/**
 * The Power input classes (GLOSSARY: Power input class) the server words its text with: the
 * server's one copy of the mod's `PowerInputs.Known` (mod/src/Btd6Mcp.Core/Contract/PowerInputs.cs,
 * research 10 section 3). The tool text, NextStep and the live walkthrough all read it from here.
 * The mod's table is the one that decides; keep the two in step when either changes.
 */
export type PowerInputClass = 'instant' | 'track' | 'placement';

export const POWER_INPUTS: ReadonlyArray<{ id: string; name: string; input: PowerInputClass }> = [
  { id: 'MonkeyBoost', name: 'Monkey Boost', input: 'instant' },
  { id: 'CashDrop', name: 'Cash Drop', input: 'instant' },
  { id: 'DartTime', name: 'Dart Time', input: 'instant' },
  { id: 'Thrive', name: 'Thrive', input: 'instant' },
  { id: 'SuperMonkeyStorm', name: 'Super Monkey Storm', input: 'instant' },
  { id: 'RoadSpikes', name: 'Road Spikes', input: 'track' },
  { id: 'GlueTrap', name: 'Glue Trap', input: 'track' },
  { id: 'MoabMine', name: 'MOAB Mine', input: 'track' },
  { id: 'CamoTrap', name: 'Camo Trap', input: 'track' },
  { id: 'EnergisingTotem', name: 'Energising Totem', input: 'placement' },
  { id: 'BananaFarmer', name: 'Banana Farmer', input: 'placement' },
  { id: 'TechBot', name: 'Tech Bot', input: 'placement' },
  { id: 'PortableLake', name: 'Portable Lake', input: 'placement' },
  { id: 'Pontoon', name: 'Pontoon', input: 'placement' },
];

/** The input class of a Power id, or undefined when the mod has not mapped it. */
export function powerInputOf(id: string): PowerInputClass | undefined {
  return POWER_INPUTS.find((p) => p.id === id)?.input;
}

/**
 * The names of the Powers of one class, as prose: "Road Spikes, Glue Trap, MOAB Mine and Camo Trap".
 * `only` keeps the first ones the text names (the owned and best-known Powers come first).
 */
export function powerNames(input: PowerInputClass, only?: number): string {
  const names = POWER_INPUTS.filter((p) => p.input === input).map((p) => p.name).slice(0, only);
  return names.length <= 1 ? (names[0] ?? '') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
}
