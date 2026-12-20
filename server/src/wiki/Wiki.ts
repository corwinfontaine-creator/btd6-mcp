/**
 * Wiki: the Bloons Wiki (bloons.fandom.com, a MediaWiki) for search_wiki and
 * read_wiki. Production adapter BloonsWiki reads the MediaWiki API with a
 * 1-hour cache; FixtureWiki serves hand-made wikitext (ADR 0006).
 */

export const WIKI_BASE_URL = 'https://bloons.fandom.com';

export interface WikiHit {
  title: string;
  url: string;
  /** Plain text around the match, when the wiki gives one. */
  snippet?: string;
}

export interface Wiki {
  search(query: string, limit: number): Promise<WikiHit[]>;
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
}
