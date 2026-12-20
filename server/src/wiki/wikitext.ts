/**
 * Wikitext to readable plain text for read_wiki: links to their visible text,
 * bold and italic marks, references, comments and HTML tags removed,
 * templates removed or reduced to their first visible argument, headings and
 * list items kept as lines, tables reduced to rows of cells.
 */

const ENTITIES: Record<string, string> = { nbsp: ' ', amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", ndash: '–', mdash: '—' };

/** A template's visible text: its first positional argument, or nothing. A named argument is one word before "=". */
function template(inner: string): string {
  const positional = inner.split('|').slice(1).filter((a) => !/^\s*[\w-]+\s*=/.test(a));
  return positional[0]?.trim() ?? '';
}

/** "Quincy (BTD6)" or "Tower:Sniper Monkey" as the pipe trick shows it: no namespace, no parenthesis or comma part. */
function pipeTrick(target: string): string {
  const name = target.trim().replace(/^[^:]*:/, '');
  const bare = name.replace(/\s*\([^)]*\)$/, '');
  return (bare !== name ? bare : name.replace(/,.*$/, '')).trim();
}

/** An internal link's visible text; files, images, categories and interlanguage links ("es:...") show nothing. */
function link(inner: string): string {
  if (/^\s*(file|image|category)\s*:/i.test(inner)) return '';
  if (/^\s*[a-z]{2,3}(-[a-z]+)?\s*:/.test(inner)) return '';
  const parts = inner.split('|');
  if (parts.length === 2 && parts[1]!.trim() === '') return pipeTrick(parts[0]!);
  return (parts.length > 1 ? parts[parts.length - 1]! : parts[0]!).trim();
}

/** Stands in for a literal bar ({{!}}) until tables and templates are split. */
const BAR = '\u0001';

/** Decodes named, decimal and hex character references; an unknown name or an invalid code point stays as written. */
export function decodeEntities(text: string): string {
  return text.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (m, name: string) => {
    if (!name.startsWith('#')) return ENTITIES[name.toLowerCase()] ?? m;
    const code = /^#x/i.test(name) ? Number.parseInt(name.slice(2), 16) : Number(name.slice(1));
    const valid = Number.isInteger(code) && code > 0 && code <= 0x10ffff && !(code >= 0xd800 && code <= 0xdfff);
    return valid ? String.fromCodePoint(code) : m;
  });
}

const TEMPLATE = /\{\{((?:(?!\{\{|\}\}|\[\[|\]\])[\s\S])*)\}\}/g;
const LINK = /\[\[([^[\]{}]*)\]\]/g;

/** Unwinds templates and links together, innermost first, so a piped link inside a template keeps its text and the other way round. */
function templatesAndLinks(text: string): string {
  let out = text;
  for (let i = 0; i < 1000; i++) {
    const next = out.replace(TEMPLATE, (_m, inner: string) => template(inner)).replace(LINK, (_m, inner: string) => link(inner));
    if (next === out) break;
    out = next;
  }
  return out;
}

function inline(text: string): string {
  let out = text
    .replace(/<!--[\s\S]*?-->/g, '')
    .replace(/<ref[^>]*\/>/gi, '')
    .replace(/<ref[^>]*>[\s\S]*?<\/ref>/gi, '')
    .replace(/\{\{\s*!\s*\}\}/g, BAR);
  out = templatesAndLinks(out);
  return out
    .replace(/\[https?:\/\/[^\s\]]+(?:\s+([^\]]*))?\]/g, (_m, label?: string) => label ?? '')
    .replace(/'{2,}/g, '')
    .replace(/<br\s*\/?>/gi, '\n')
    .replace(/<\/?[a-z][^>]*>/gi, '')
    .replace(/__[A-Z]+__/g, '');
}

/** A table cell without its attributes ("style=... | text" gives "text"). */
function cell(raw: string): string {
  const bar = raw.search(/(?<!\|)\|(?!\|)/);
  const text = bar >= 0 && raw.slice(0, bar).includes('=') ? raw.slice(bar + 1) : raw;
  return text.trim();
}

export function plainText(wikitext: string): string {
  const lines: string[] = [];
  /** The next number of each ordered-list depth; a line that is not a list item starts them over. */
  const counts: number[] = [];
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
      counts.length = 0;
      row = [];
      continue;
    }
    const heading = /^(={2,6})\s*(.+?)\s*\1$/.exec(line);
    if (heading) {
      counts.length = 0;
      lines.push(`${'#'.repeat(heading[1]!.length)} ${heading[2]}`);
      continue;
    }
    const list = /^([*#:;]+)\s*(.*)$/.exec(line);
    if (list) {
      const marks = list[1]!;
      const depth = marks.length;
      counts.length = depth;
      let bullet = '';
      if (marks.endsWith('#')) {
        counts[depth - 1] = (counts[depth - 1] ?? 0) + 1;
        bullet = `${counts[depth - 1]}. `;
      } else {
        counts[depth - 1] = 0;
        if (marks.endsWith('*')) bullet = '- ';
      }
      lines.push(`${'  '.repeat(depth - 1)}${bullet}${list[2]}`);
      continue;
    }
    counts.length = 0;
    lines.push(line);
  }
  if (row !== undefined) flush();
  return decodeEntities(
    lines
      .map((l) => l.replace(/(\S) {2,}/g, '$1 ').trimEnd())
      .filter((l) => l.trim() !== '')
      .join('\n'),
  ).replaceAll(BAR, '|');
}
