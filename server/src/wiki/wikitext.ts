/**
 * Wikitext to readable plain text for read_wiki: links to their visible text,
 * bold and italic marks, references, comments and HTML tags removed,
 * templates removed or reduced to their first visible argument, headings and
 * list items kept as lines, tables reduced to rows of cells.
 */

const ENTITIES: Record<string, string> = { nbsp: ' ', amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", ndash: '–', mdash: '—' };

/** Replaces the innermost match of `pattern` until none is left, so nested markup unwinds from the inside. */
function unwind(text: string, pattern: RegExp, replace: (inner: string) => string): string {
  let out = text;
  for (let i = 0; i < 1000; i++) {
    const next = out.replace(pattern, (_m, inner: string) => replace(inner));
    if (next === out) break;
    out = next;
  }
  return out;
}

/** A template's visible text: its first positional argument, or nothing. */
function template(inner: string): string {
  const positional = inner.split('|').slice(1).filter((a) => !/^\s*[\w -]+\s*=/.test(a));
  return positional[0]?.trim() ?? '';
}

/** An internal link's visible text; files, images and categories show nothing. */
function link(inner: string): string {
  if (/^\s*(file|image|category)\s*:/i.test(inner)) return '';
  const parts = inner.split('|');
  return (parts.length > 1 ? parts[parts.length - 1]! : parts[0]!).trim();
}

function inline(text: string): string {
  let out = text
    .replace(/<!--[\s\S]*?-->/g, '')
    .replace(/<ref[^>]*\/>/gi, '')
    .replace(/<ref[^>]*>[\s\S]*?<\/ref>/gi, '');
  out = unwind(out, /\{\{([^{}]*)\}\}/g, template);
  out = unwind(out, /\[\[([^[\]]*)\]\]/g, link);
  return out
    .replace(/\[https?:\/\/[^\s\]]+(?:\s+([^\]]*))?\]/g, (_m, label?: string) => label ?? '')
    .replace(/'{2,}/g, '')
    .replace(/<br\s*\/?>/gi, '\n')
    .replace(/<\/?[a-z][^>]*>/gi, '')
    .replace(/__[A-Z]+__/g, '')
    .replace(/&(#\d+|[a-z]+);/gi, (m, name: string) =>
      name.startsWith('#') ? String.fromCodePoint(Number(name.slice(1))) : (ENTITIES[name.toLowerCase()] ?? m),
    );
}

/** A table cell without its attributes ("style=... | text" gives "text"). */
function cell(raw: string): string {
  const bar = raw.search(/(?<!\|)\|(?!\|)/);
  const text = bar >= 0 && raw.slice(0, bar).includes('=') ? raw.slice(bar + 1) : raw;
  return text.trim();
}

export function plainText(wikitext: string): string {
  const lines: string[] = [];
  let row: string[] | undefined;
  const flush = () => {
    if (row && row.length > 0) lines.push(row.join(' | '));
    row = [];
  };
  for (const raw of inline(wikitext).split('\n')) {
    const line = raw.trim();
    if (row !== undefined) {
      if (line.startsWith('|}')) {
        flush();
        row = undefined;
      } else if (line.startsWith('|+')) lines.push(line.slice(2).trim());
      else if (line.startsWith('|-')) flush();
      else if (line.startsWith('!')) row.push(...line.slice(1).split(/!!|\|\|/).map(cell));
      else if (line.startsWith('|')) row.push(...line.slice(1).split('||').map(cell));
      else if (line && row.length > 0) row[row.length - 1] = `${row[row.length - 1]} ${line}`.trim();
      else if (line) lines.push(line);
      continue;
    }
    if (line.startsWith('{|')) {
      row = [];
      continue;
    }
    const heading = /^(={2,6})\s*(.+?)\s*\1$/.exec(line);
    if (heading) {
      lines.push(`${'#'.repeat(heading[1]!.length)} ${heading[2]}`);
      continue;
    }
    const list = /^([*#:;]+)\s*(.*)$/.exec(line);
    if (list) {
      const marks = list[1]!;
      const bullet = marks.endsWith('*') ? '- ' : marks.endsWith('#') ? '1. ' : '';
      lines.push(`${'  '.repeat(marks.length - 1)}${bullet}${list[2]}`);
      continue;
    }
    lines.push(line);
  }
  if (row !== undefined) flush();
  return lines
    .map((l) => l.replace(/(\S) {2,}/g, '$1 ').trimEnd())
    .filter((l) => l.trim() !== '')
    .join('\n');
}
