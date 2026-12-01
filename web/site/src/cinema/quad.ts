// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Lays a w×h element onto four points (tl, tr, br, bl) with a perspective
// homography, as a CSS matrix3d. Used to put live HTML views of the product
// exactly on the screens of panels rendered in Blender (their corners are
// exported per frame), so no interface text lives in a texture.
export type Pt = readonly [number, number];

export function quadMatrix(w: number, h: number, q: readonly Pt[]): string {
  const [x0, y0] = q[0]!, [x1, y1] = q[1]!, [x2, y2] = q[2]!, [x3, y3] = q[3]!;
  const dx1 = x1 - x2, dx2 = x3 - x2, dy1 = y1 - y2, dy2 = y3 - y2;
  const sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
  const den = dx1 * dy2 - dx2 * dy1 || 1e-9;
  const g = (sx * dy2 - dx2 * sy) / den;
  const k = (dx1 * sy - sx * dy1) / den;
  const a = x1 - x0 + g * x1, b = x3 - x0 + k * x3;
  const d = y1 - y0 + g * y1, e = y3 - y0 + k * y3;
  const m = [a / w, d / w, 0, g / w, b / h, e / h, 0, k / h, 0, 0, 1, 0, x0, y0, 0, 1];
  return `matrix3d(${m.map((v) => +v.toFixed(7)).join(',')})`;
}
