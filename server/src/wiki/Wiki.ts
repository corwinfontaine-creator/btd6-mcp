/**
 * Wiki: the Bloons Wiki (bloons.fandom.com, a MediaWiki) for search_wiki and
 * read_wiki. Production adapter BloonsWiki reads the MediaWiki API with a
 * 1-hour cache of at most CACHE_ENTRIES answers; FixtureWiki serves hand-made wikitext (ADR 0006).
 */

import type { Clock } from '../opendata/OpenData.js';
import { decodeEntities } from './wikitext.js';

export const WIKI_BASE_URL = 'https://bloons.fandom.com';

/** Why the wiki could not answer: the page does not exist (or its title is invalid), or the wiki could not be reached. */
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
  /** The URL fragment the wiki gives the heading, when it gives one. */
  anchor?: string;
}

export interface WikiOutline {
  /** The page's own title, after any redirect. */
  title: string;
  url: string;
  sections: WikiSection[];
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

/** Where a heading is not a heading: inside a comment or a <pre>, <nowiki>, <syntaxhighlight> or <source> block. */
const VERBATIM = /<!--|-->|<(\/?)(pre|nowiki|syntaxhighlight|source)\b[^>]*?(\/?)>/gi;

/** What still has to close after `line`, given what was open before it: "-->", a tag name, or nothing. */
function stillOpen(line: string, open: string | undefined): string | undefined {
  let now = open;
  for (const m of line.matchAll(VERBATIM)) {
    const [token, closing, tag, selfClosing] = m;
    if (now === undefined) {
      if (token === '<!--') now = '-->';
      else if (tag && !closing && !selfClosing) now = tag.toLowerCase();
    } else if (now === '-->' ? token === '-->' : closing && tag?.toLowerCase() === now) {
      now = undefined;
    }
  }
  return now;
}

/** Splits wikitext the way MediaWiki numbers sections: the lead is 0, then each heading in order from 1. */
export function splitSections(wikitext: string): Array<WikiSection & { text: string }> {
  const parts: Array<WikiSection & { text: string }> = [{ index: 0, heading: '', level: 1, text: '' }];
  let open: string | undefined;
  for (const line of wikitext.split('\n')) {
    const m = open === undefined ? HEADING.exec(line) : null;
    if (m) parts.push({ index: parts.length, heading: m[2]!, level: m[1]!.length, text: `${line}\n` });
    else parts[parts.length - 1]!.text += `${line}\n`;
    open = stillOpen(line, open);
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
    const [, ...sections] = splitSections(text);
    return {
      title: page,
      url: pageUrl(this.baseUrl, page),
      sections: sections.map(({ index, heading, level }) => ({ index, heading, level })),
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

const TTL_MS = 60 * 60 * 1000;
/** How many API answers the cache keeps; past that the least recently used goes. */
export const CACHE_ENTRIES = 200;
const TIMEOUT_MS = 10_000;
export const USER_AGENT = 'btd6-mcp (+https://github.com/corwinfontaine-creator/btd6-mcp)';

interface ApiError {
  error?: { code?: string; info?: string };
}
interface ApiSearch {
  query?: { search?: Array<{ title?: string; snippet?: string }> };
}
interface ApiParse {
  parse?: {
    title?: string;
    sections?: Array<{ line?: string; level?: string; index?: string; anchor?: string }>;
    wikitext?: string;
  };
}

/** Production adapter: the MediaWiki API of bloons.fandom.com (formatversion=2), cached for an hour. */
export class BloonsWiki implements Wiki {
  private readonly cache = new Map<string, { at: number; json: unknown }>();

  constructor(
    private readonly baseUrl = WIKI_BASE_URL,
    private readonly fetchFn: typeof fetch = fetch,
    private readonly clock: Clock = () => Date.now(),
  ) {}

  async search(query: string, limit: number): Promise<WikiHit[]> {
    const json = (await this.api({ action: 'query', list: 'search', srsearch: query, srlimit: String(limit) })) as ApiSearch;
    return (json.query?.search ?? []).flatMap((hit) => {
      if (typeof hit.title !== 'string') return [];
      const snippet = (hit.snippet ?? '').replace(/<[^>]*>/g, '').replace(/&quot;/g, '"').replace(/&amp;/g, '&').trim();
      return [{ title: hit.title, url: pageUrl(this.baseUrl, hit.title), ...(snippet ? { snippet } : {}) }];
    });
  }

  async outline(page: string): Promise<WikiOutline> {
    const json = (await this.api({ action: 'parse', page, prop: 'sections', redirects: '1' })) as ApiParse;
    const title = json.parse?.title ?? page;
    // Sections a template brings in have indexes like "T-1" and cannot be read by number: leave them out.
    const sections = (json.parse?.sections ?? []).flatMap((s) =>
      typeof s.index === 'string' && /^\d+$/.test(s.index) && typeof s.line === 'string'
        ? [
            {
              index: Number(s.index),
              heading: decodeEntities(s.line.replace(/<[^>]*>/g, '')),
              level: Number(s.level ?? 2),
              ...(typeof s.anchor === 'string' ? { anchor: s.anchor } : {}),
            },
          ]
        : [],
    );
    return { title, url: pageUrl(this.baseUrl, title), sections };
  }

  async section(page: string, index: number): Promise<WikiPageText> {
    const json = (await this.api({ action: 'parse', page, prop: 'wikitext', section: String(index), redirects: '1' })) as ApiParse;
    const title = json.parse?.title ?? page;
    return { title, url: pageUrl(this.baseUrl, title), wikitext: json.parse?.wikitext ?? '' };
  }

  private async api(params: Record<string, string>): Promise<unknown> {
    const url = new URL('api.php', this.baseUrl.endsWith('/') ? this.baseUrl : `${this.baseUrl}/`);
    for (const [k, v] of Object.entries({ ...params, format: 'json', formatversion: '2' })) url.searchParams.set(k, v);
    const key = url.toString();
    const now = this.clock();
    const cached = this.cache.get(key);
    if (cached) {
      this.cache.delete(key);
      if (now - cached.at < TTL_MS) {
        this.cache.set(key, cached);
        return cached.json;
      }
    }

    let json: unknown;
    try {
      const response = await this.fetchFn(url, { headers: { 'User-Agent': USER_AGENT }, signal: AbortSignal.timeout(TIMEOUT_MS) });
      if (!response.ok) throw new WikiError('unavailable', `it answered HTTP ${response.status}`);
      json = await response.json();
    } catch (error) {
      if (error instanceof WikiError) throw error;
      const reason = error instanceof Error && error.name === 'TimeoutError' ? `no answer in ${TIMEOUT_MS / 1000} s` : error instanceof Error ? error.message : String(error);
      throw new WikiError('unavailable', reason);
    }
    const apiError = (json as ApiError).error;
    if (apiError) {
      if (apiError.code === 'missingtitle' || apiError.code === 'invalidtitle') throw new WikiError('missing_page', apiError.info ?? 'missing page');
      throw new WikiError('unavailable', `${apiError.code ?? 'error'}: ${apiError.info ?? ''}`.trim());
    }
    this.cache.set(key, { at: now, json });
    if (this.cache.size > CACHE_ENTRIES) this.cache.delete(this.cache.keys().next().value!);
    return json;
  }
}
