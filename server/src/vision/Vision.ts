/**
 * Vision (design §1.2, ADR 0008): the mod's screenshot with a World Position
 * grid drawn over it. Resizes to a 1568 px long edge (2576 max, never
 * enlarging), corrects the mod's affine fit for the resize, draws the grid as
 * SVG through the fit, and warns when the fit's residual is large.
 */
import sharp from 'sharp';

/** pixel = [a·x + b·y + c, d·x + e·y + f] for a World Position (x, y). */
export interface AffineFit {
  worldToPixel: [number, number, number, number, number, number];
  residualPx: number;
}

export interface ComposeOptions {
  /** Grid spacing in World Position units. Default 20. */
  gridStep?: number;
  /** Long edge of the result in pixels. Default 1568, max 2576. */
  longEdge?: number;
}

export interface Composed {
  png: Buffer;
  width: number;
  height: number;
  /** The fit for the returned image. */
  fit: AffineFit;
  legend: string;
}

export const DEFAULT_LONG_EDGE = 1568;
export const MAX_LONG_EDGE = 2576;
/** Above this residual (in returned-image pixels) the legend warns. */
export const RESIDUAL_WARN_PX = 3;

const r2 = (v: number) => {
  const rounded = Math.round(v * 100) / 100;
  return Object.is(rounded, -0) ? 0 : rounded;
};

function toPixel(fit: AffineFit, x: number, y: number): [number, number] {
  const [a, b, c, d, e, f] = fit.worldToPixel;
  return [a * x + b * y + c, d * x + e * y + f];
}

/** SVG coordinates of a fit pixel: the fit gives pixel indices, SVG puts pixel i's centre at i + 0.5. */
function toSvg(fit: AffineFit, x: number, y: number): [number, number] {
  const [px, py] = toPixel(fit, x, y);
  return [px + 0.5, py + 0.5];
}

function toWorld(fit: AffineFit, px: number, py: number): [number, number] {
  const [a, b, c, d, e, f] = fit.worldToPixel;
  const det = a * e - b * d;
  const u = px - c;
  const v = py - f;
  return [(e * u - b * v) / det, (a * v - d * u) / det];
}

/** The grid as an SVG the size of the image: one line per gridStep on each axis, each labelled. */
export function gridOverlay(width: number, height: number, fit: AffineFit, gridStep: number): string {
  const corners = [toWorld(fit, 0, 0), toWorld(fit, width, 0), toWorld(fit, 0, height), toWorld(fit, width, height)];
  const xs = corners.map((c) => c[0]);
  const ys = corners.map((c) => c[1]);
  const [minX, maxX, minY, maxY] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)];
  const eps = 1e-6;
  const lines: string[] = [];
  const labels: string[] = [];
  const label = (v: number) => String(r2(v));

  for (let k = Math.ceil(minX / gridStep - eps); k * gridStep <= maxX + eps; k++) {
    const wx = k * gridStep;
    const p = toSvg(fit, wx, minY);
    const q = toSvg(fit, wx, maxY);
    lines.push(`<line x1="${r2(p[0])}" y1="${r2(p[1])}" x2="${r2(q[0])}" y2="${r2(q[1])}" stroke-width="${wx === 0 ? 2 : 1}"/>`);
    const top = p[1] <= q[1] ? p : q;
    labels.push(`<text x="${r2(top[0] + 2)}" y="${r2(Math.max(top[1], 0) + 11)}">${label(wx)}</text>`);
  }
  for (let k = Math.ceil(minY / gridStep - eps); k * gridStep <= maxY + eps; k++) {
    const wy = k * gridStep;
    const p = toSvg(fit, minX, wy);
    const q = toSvg(fit, maxX, wy);
    lines.push(`<line x1="${r2(p[0])}" y1="${r2(p[1])}" x2="${r2(q[0])}" y2="${r2(q[1])}" stroke-width="${wy === 0 ? 2 : 1}"/>`);
    const left = p[0] <= q[0] ? p : q;
    labels.push(`<text x="${r2(Math.max(left[0], 0) + 2)}" y="${r2(Math.max(left[1] - 2, 11))}">${label(wy)}</text>`);
  }
  return [
    `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">`,
    `<g stroke="#ffff00" stroke-opacity="0.8" shape-rendering="crispEdges" fill="none">`,
    ...lines,
    `</g>`,
    `<g font-family="sans-serif" font-size="11" fill="#ffff00" stroke="#000000" stroke-width="0.4">`,
    ...labels,
    `</g>`,
    `</svg>`,
  ].join('\n');
}

export async function compose(image: Buffer, fit: AffineFit | undefined, options: ComposeOptions = {}): Promise<Composed> {
  const gridStep = options.gridStep ?? 20;
  const longEdge = Math.min(options.longEdge ?? DEFAULT_LONG_EDGE, MAX_LONG_EDGE);
  const meta = await sharp(image).metadata();
  const w0 = meta.width ?? 0;
  const h0 = meta.height ?? 0;
  const scale = Math.min(1, longEdge / Math.max(w0, h0));
  const width = Math.round(w0 * scale);
  const height = Math.round(h0 * scale);
  const sx = width / w0;
  const sy = height / h0;

  let pipeline = sharp(image);
  if (width !== w0 || height !== h0) pipeline = pipeline.resize(width, height, { fit: 'fill' });
  const size = `Image ${width}×${height} px.`;

  if (!fit) {
    const png = await pipeline.png().toBuffer();
    const identity: AffineFit = { worldToPixel: [1, 0, 0, 0, 1, 0], residualPx: 0 };
    return { png, width, height, fit: identity, legend: `No World Position grid (no Map on screen). ${size}` };
  }

  const [a, b, c, d, e, f] = fit.worldToPixel;
  const residualPx = fit.residualPx * Math.max(sx, sy);
  const scaled: AffineFit = { worldToPixel: [a * sx, b * sx, c * sx, d * sy, e * sy, f * sy], residualPx };
  // Resize first, then draw on the resized image (sharp applies resize before composite).
  const resized = await pipeline.png().toBuffer();
  const png = await sharp(resized)
    .composite([{ input: Buffer.from(gridOverlay(width, height, scaled, gridStep)), top: 0, left: 0 }])
    .png()
    .toBuffer();
  let legend = `World Position grid every ${r2(gridStep)} units: x labels along the top edge, y labels along the left edge. ${size}`;
  if (residualPx > RESIDUAL_WARN_PX) {
    legend += ` Warning: the grid may be off by up to ${Math.round(residualPx)} px; confirm positions with check_placement.`;
  }
  return { png, width, height, fit: scaled, legend };
}
