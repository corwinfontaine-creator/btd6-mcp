/**
 * Vision (seam 5): real sharp on tiny generated images. Expected pixel
 * positions are worked out by hand from each fit.
 */
import sharp from 'sharp';
import { afterEach, describe, expect, it } from 'vitest';
import { compose, gridOverlay, type AffineFit } from '../src/vision/Vision.js';
import { FakeBridge } from './support/FakeBridge.js';
import { inMatch } from './support/envelopes.js';
import { connect, textOf, type Harness } from './support/harness.js';

async function blackJpeg(width: number, height: number): Promise<Buffer> {
  return sharp({ create: { width, height, channels: 3, background: { r: 0, g: 0, b: 0 } } }).jpeg().toBuffer();
}

async function pixel(png: Buffer, x: number, y: number): Promise<[number, number, number]> {
  const { data, info } = await sharp(png).removeAlpha().raw().toBuffer({ resolveWithObject: true });
  const i = (y * info.width + x) * info.channels;
  return [data[i]!, data[i + 1]!, data[i + 2]!];
}

const isGrid = ([r, g, b]: [number, number, number]) => r > 120 && g > 120 && b < 80;
const isDark = ([r, g, b]: [number, number, number]) => r < 40 && g < 40 && b < 40;

/** 1 px per unit, origin at the centre, y up (pixel y down). */
const centred = (w: number, h: number, residualPx = 0): AffineFit => ({ worldToPixel: [1, 0, w / 2, 0, -1, h / 2], residualPx });

describe('gridOverlay', () => {
  it('draws one line per gridStep across the visible World Positions, each labelled', () => {
    const svg = gridOverlay(40, 40, centred(40, 40), 20);
    const lines = [...svg.matchAll(/<line x1="([-\d.]+)" y1="([-\d.]+)" x2="([-\d.]+)" y2="([-\d.]+)"/g)].map((m) => m.slice(1).map(Number));
    // The view spans x and y from -20 to 20: lines at -20, 0 and 20 on each axis.
    const vertical = lines.filter(([x1, , x2]) => x1 === x2).map(([x1, y1, , y2]) => [x1, Math.min(y1!, y2!), Math.max(y1!, y2!)]);
    const horizontal = lines.filter(([, y1, , y2]) => y1 === y2).map(([x1, y1, x2]) => [y1, Math.min(x1!, x2!), Math.max(x1!, x2!)]);
    // A fit gives pixel centres; a 1 px line is drawn on the centre of its pixel (+0.5).
    expect(vertical.sort((a, b) => a[0]! - b[0]!)).toEqual([[0.5, 0.5, 40.5], [20.5, 0.5, 40.5], [40.5, 0.5, 40.5]]);
    expect(horizontal.sort((a, b) => a[0]! - b[0]!)).toEqual([[0.5, 0.5, 40.5], [20.5, 0.5, 40.5], [40.5, 0.5, 40.5]]);
    const labels = [...svg.matchAll(/<text[^>]*>([^<]*)<\/text>/g)].map((m) => m[1]);
    expect(labels.sort()).toEqual(['-20', '-20', '0', '0', '20', '20'].sort());
    expect(svg).toMatch(/^<svg xmlns="http:\/\/www\.w3\.org\/2000\/svg" width="40" height="40"/);
  });
});

describe('compose', () => {
  it('draws the grid over the image where the fit puts it', async () => {
    const out = await compose(await blackJpeg(64, 64), centred(64, 64), { gridStep: 16 });
    expect([out.width, out.height]).toEqual([64, 64]);
    expect((await sharp(out.png).metadata()).format).toBe('png');
    // World x = -16 is pixel column 16; row 40 lies between the horizontal lines (pixel rows 16, 32, 48).
    expect(isGrid(await pixel(out.png, 16, 40))).toBe(true);
    expect(isDark(await pixel(out.png, 24, 40))).toBe(true);
    expect(out.legend).toBe('World Position grid every 16 units: x labels along the top edge, y labels along the left edge. Image 64×64 px.');
  });

  it('resizes to the long edge and corrects the fit for the resize', async () => {
    const out = await compose(await blackJpeg(200, 100), centred(200, 100), { gridStep: 20, longEdge: 100 });
    expect([out.width, out.height]).toEqual([100, 50]);
    expect(out.fit.worldToPixel).toEqual([0.5, 0, 50, 0, -0.5, 25]);
    // World x = 40 → pixel 0.5·40 + 50 = 70. Row 20 lies between horizontal lines (rows 5, 15, 25, ...) and below the labels.
    expect(isGrid(await pixel(out.png, 70, 20))).toBe(true);
    expect(isDark(await pixel(out.png, 75, 20))).toBe(true);
  });

  it('defaults to a 1568 px long edge and never enlarges', async () => {
    const big = await compose(await blackJpeg(2560, 1440), centred(2560, 1440));
    expect([big.width, big.height]).toEqual([1568, 882]);
    const small = await compose(await blackJpeg(64, 32), centred(64, 32), { longEdge: 2576 });
    expect([small.width, small.height]).toEqual([64, 32]);
  });

  it('warns when the fit residual is large, in pixels of the returned image', async () => {
    const out = await compose(await blackJpeg(200, 100), centred(200, 100, 10), { longEdge: 100 });
    expect(out.legend).toBe(
      'World Position grid every 20 units: x labels along the top edge, y labels along the left edge. Image 100×50 px. Warning: the grid may be off by up to 5 px; confirm positions with check_placement.',
    );
  });

  it('returns the image without a grid when there is no fit', async () => {
    const out = await compose(await blackJpeg(64, 64), undefined);
    expect(out.legend).toBe('No World Position grid (no Map on screen). Image 64×64 px.');
    expect(isDark(await pixel(out.png, 16, 40))).toBe(true);
  });
});

describe('the screenshot tool', () => {
  let h: Harness | undefined;
  let fake: FakeBridge | undefined;
  afterEach(async () => {
    await h?.close();
    fake?.assertDone();
  });

  it('returns the composed PNG and the legend before the Turn Report', async () => {
    fake = new FakeBridge();
    h = await connect({ bridge: fake });
    const jpeg = await blackJpeg(64, 64);
    fake.expect({
      endpoint: 'run',
      body: { plan: 'capture', args: { gridStep: 16 } },
      reply: inMatch({ result: { mime: 'image/jpeg', jpeg: jpeg.toString('base64'), width: 64, height: 64, ...centred(64, 64), samplesUsed: 9 } }),
    });
    const result = await h.client.callTool({ name: 'screenshot', arguments: { gridStep: 16 } });
    const [image] = result.content as Array<{ type: string; data: string; mimeType: string }>;
    expect(image?.type).toBe('image');
    expect(image?.mimeType).toBe('image/png');
    expect(isGrid(await pixel(Buffer.from(image!.data, 'base64'), 16, 40))).toBe(true);
    expect(textOf(result)).toBe(
      'World Position grid every 16 units: x labels along the top edge, y labels along the left edge. Image 64×64 px. Match m-7f3a: Monkey Meadow, Hard, CHIMPS. Round 6 of 100 next. Cash 650, Lives 1. No Towers.',
    );
    expect(result.structuredContent).toMatchObject({ result: { width: 64, height: 64, fit: centred(64, 64) } });
    expect(JSON.stringify(result.structuredContent)).not.toContain(jpeg.toString('base64').slice(0, 40));
  });
});
