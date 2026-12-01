// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Cover-fit of a rendered frame into a box, with CSS object-position semantics
// (fx, fy in 0..1). The same crop drives the <video> (object-position), the
// canvas (drawImage source rect) and the overlay SVG (viewBox), so live
// overlays land exactly on the rendered pixels.
export interface Crop { x: number; y: number; w: number; h: number }

// `z` > 1 zooms out of the cover fit (never past the frame's full width): the
// crop is then taller than the frame and the box gets empty bands above and
// below, which the scene's edge fade turns into darkness; `fy` then places the
// picture's band in the box (0.5 centres it, as before).
export function cover(fw: number, fh: number, bw: number, bh: number, fx = 0.5, fy = 0.5, z = 1): Crop {
  const s = Math.max(Math.max(bw / fw, bh / fh) / Math.max(1, z), bw / fw);
  const w = bw / s, h = bh / s;
  return { x: (fw - w) * fx, y: (fh - h) * fy, w, h };
}

/** A point given in normalised frame coordinates, in frame pixels. */
export const px = (p: readonly number[], fw: number, fh: number): [number, number] => [p[0]! * fw, p[1]! * fh];
