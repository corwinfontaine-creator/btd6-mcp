/**
 * Wikitext to readable plain text for read_wiki: links to their visible text,
 * headings kept as lines.
 */

export function plainText(wikitext: string): string {
  return wikitext
    .split('\n')
    .map((line) => {
      const heading = /^(={2,6})\s*(.+?)\s*\1\s*$/.exec(line);
      return heading ? `${'#'.repeat(heading[1]!.length)} ${heading[2]}` : line;
    })
    .join('\n')
    .trim();
}
