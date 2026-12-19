/** Vision (design §1.2): the screenshot with a World Position grid. */

/** pixel = [a·x + b·y + c, d·x + e·y + f] for a World Position (x, y). */
export interface AffineFit {
  worldToPixel: [number, number, number, number, number, number];
  residualPx: number;
}

export interface ComposeOptions {
  gridStep?: number;
  longEdge?: number;
}

export interface Composed {
  png: Buffer;
  width: number;
  height: number;
  fit: AffineFit;
  legend: string;
}

export async function compose(_image: Buffer, _fit: AffineFit | undefined, _options: ComposeOptions = {}): Promise<Composed> {
  throw new Error('not implemented');
}
