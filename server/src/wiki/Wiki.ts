/**
 * Wiki: the Bloons Wiki (bloons.fandom.com, a MediaWiki) for search_wiki and
 * read_wiki. Production adapter BloonsWiki reads the MediaWiki API with a
 * 1-hour cache; FixtureWiki serves hand-made wikitext (ADR 0006).
 */

export const WIKI_BASE_URL = 'https://bloons.fandom.com';

/** Why the wiki could not answer: the page does not exist, or the wiki could not be reached. */
export class WikiError extends Error {
  constructor(
    readonly code: 'missing_page' | 'unavailable',
    message: string,
  ) {
    super(message);
    this.name = 'WikiError';
  }
}

export interface WikiHit {
  title: string;
  url: string;
  /** Plain text around the match, when the wiki gives one. */
  snippet?: string;
}

/** One heading of a page. `index` is what MediaWiki calls the section number to read it by. */
export interface WikiSection {
  index: number;
  heading: string;
  /** Heading level: 2 for ==H==, 3 for ===H===, and so on. */
  level: number;
}

export interface WikiOutline {
  /** The page's own title, after any redirect. */
  title: string;
  url: string;
  sections: WikiSection[];
  /** The wikitext before the first heading. */
  lead: string;
}

export interface Wiki {
  search(query: string, limit: number): Promise<WikiHit[]>;
  outline(page: string): Promise<WikiOutline>;
  /** The wikitext of section `index` (0 is the lead), with its subsections, as MediaWiki's section=N gives it. */
  section(page: string, index: number): Promise<WikiPageText>;
}

export interface WikiPageText {
  title: string;
  url: string;
  wikitext: string;
}

const HEADING = /^(={2,6})\s*(.+?)\s*\1\s*$/;

/** Splits wikitext the way MediaWiki numbers sections: the lead is 0, then each heading in order from 1. */
export function splitSections(wikitext: string): Array<WikiSection & { text: string }> {
  const parts: Array<WikiSection & { text: string }> = [{ index: 0, heading: '', level: 1, text: '' }];
  for (const line of wikitext.split('\n')) {
    const m = HEADING.exec(line);
    if (m) parts.push({ index: parts.length, heading: m[2]!, level: m[1]!.length, text: `${line}\n` });
    else parts[parts.length - 1]!.text += `${line}\n`;
  }
  return parts;
}

/** The address of a page on the wiki: spaces become underscores, as MediaWiki writes them. */
export function pageUrl(baseUrl: string, title: string): string {
  const path = encodeURIComponent(title.replace(/ /g, '_')).replace(/%2F/g, '/').replace(/%3A/g, ':');
  return `${baseUrl.replace(/\/$/, '')}/wiki/${path}`;
}

/** Hand-made pages for tests: title -> wikitext. Search finds pages whose title or text has any query word. */
export class FixtureWiki implements Wiki {
  constructor(
    private readonly pages: Record<string, string>,
    private readonly baseUrl = WIKI_BASE_URL,
  ) {}

  async search(query: string, limit: number): Promise<WikiHit[]> {
    const words = query.toLowerCase().split(/\s+/).filter(Boolean);
    return Object.entries(this.pages)
      .filter(([title, text]) => words.some((w) => `${title}\n${text}`.toLowerCase().includes(w)))
      .slice(0, limit)
      .map(([title]) => ({ title, url: pageUrl(this.baseUrl, title) }));
  }

  async outline(page: string): Promise<WikiOutline> {
    const text = this.pages[page];
    if (text === undefined) throw new WikiError('missing_page', `No page ${page}`);
    const [lead, ...sections] = splitSections(text);
    return {
      title: page,
      url: pageUrl(this.baseUrl, page),
      sections: sections.map(({ index, heading, level }) => ({ index, heading, level })),
      lead: lead!.text,
    };
  }

  async section(page: string, index: number): Promise<WikiPageText> {
    const parts = splitSections(this.pages[page] ?? '');
    const first = parts[index]!;
    let wikitext = first.text;
    for (const part of parts.slice(index + 1)) {
      if (index === 0 || part.level <= first.level) break;
      wikitext += part.text;
    }
    return { title: page, url: pageUrl(this.baseUrl, page), wikitext };
  }
}
