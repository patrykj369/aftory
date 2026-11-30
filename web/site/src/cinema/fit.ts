// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Cover-fit of a rendered frame into a box, with CSS object-position semantics
// (fx, fy in 0..1). The same crop drives the <video> (object-position), the
// canvas (drawImage source rect) and the overlay SVG (viewBox), so live
// overlays land exactly on the rendered pixels.
export interface Crop { x: number; y: number; w: number; h: number }

export function cover(fw: number, fh: number, bw: number, bh: number, fx = 0.5, fy = 0.5): Crop {
  const s = Math.max(bw / fw, bh / fh);
  const w = bw / s, h = bh / s;
  return { x: (fw - w) * fx, y: (fh - h) * fy, w, h };
}

/** A point given in normalised frame coordinates, in frame pixels. */
export const px = (p: readonly number[], fw: number, fh: number): [number, number] => [p[0]! * fw, p[1]! * fh];
