// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Keeps a live screen whole when the stage is narrower than the rendered frame.
// The cover crop shows only part of the frame's width; as the camera moves, a
// screen can slide past the crop's edge on one screen shape and not on another.
// From the screen's horizontal extent in every frame, this works out per frame
// the crop positions (object-position x, 0..1) that keep it whole, stays as
// close as allowed to the usual position, and smooths the result over
// neighbouring frames so the slide reads as part of the camera move. Where the
// screen is wider than the crop, it may ask for a zoom out (up to `zmax`).
export type Extent = readonly [number, number]; // x0, x1 in base-frame coordinates (0..1)

const smooth = (v: number[], R: number) => v.map((_, i) => {
  let t = 0, n = 0;
  for (let d = -R; d <= R; d++) { const x = v[i + d]; if (x !== undefined) { t += x; n++; } }
  return t / n;
});

export interface Plan { z: number[]; fx: number[] }

/** A planner for one scene: `ext` per frame in the base track, `base` its aspect. */
/** `ext`: per frame, the x extents of the screens to keep (in the base track). */
export function follower(ext: Extent[][], base: number) {
  const cache = new Map<string, Plan>();
  return (aspect: number, cw: number, dflt: number, zmax = 1, m = 0.02): Plan => {
    const key = `${aspect.toFixed(3)}:${cw.toFixed(4)}:${dflt.toFixed(4)}:${zmax}:${m}`;
    const hit = cache.get(key);
    if (hit) return hit;
    const k = base / aspect;
    // in this track's frame; a screen past the rendered frame's edge cannot be followed
    const e = ext.map((xs) => {
      let a = 1, b = 0;
      for (const x of xs) {
        const x0 = 0.5 + (x[0] - 0.5) * k, x1 = 0.5 + (x[1] - 0.5) * k;
        if (x0 < -0.02 || x1 > 1.02) continue;
        a = Math.min(a, x0); b = Math.max(b, x1);
      }
      return b > a ? ([a, b] as const) : null;
    });
    const need = e.map((x) => (x ? Math.min(zmax, Math.max(1, (x[1] - x[0] + 2 * m) / cw)) : 1));
    const z = smooth(need.map((_, i) => Math.max(...need.slice(Math.max(0, i - 4), i + 5))), 4);
    const range = e.map((x, i) => {
      if (!x) return [0, 1] as const; // nothing to keep in this frame
      const [x0, x1] = x, w = Math.min(1, cw * z[i]!);
      if (w >= 0.999) return [0.5, 0.5] as const;
      const lo = Math.max(0, (x1 + m - w) / (1 - w)), hi = Math.min(1, (x0 - m) / (1 - w));
      return lo <= hi ? ([lo, hi] as const) : ([(lo + hi) / 2, (lo + hi) / 2] as const);
    });
    const fit = (v: number[]) => v.map((f, i) => Math.min(range[i]![1], Math.max(range[i]![0], f)));
    let fx = fit(range.map(() => dflt));
    for (let r = 0; r < 4; r++) fx = fit(smooth(fx, 4));
    const plan = { z, fx };
    cache.set(key, plan);
    return plan;
  };
}

/** A per-frame value at progress p (0..1), linear between frames. */
export const along = (v: number[], p: number) => {
  const at = Math.min(v.length - 1, Math.max(0, p * (v.length - 1))), i = Math.floor(at);
  return v[i]! + ((v[i + 1] ?? v[i]!) - v[i]!) * (at - i);
};

/** x extent of a set of quads/points in one frame, or null when none is there. */
export const xExtent = (pts: number[][]): Extent | null => {
  if (!pts.length) return null;
  const xs = pts.map((p) => p[0]!);
  return [Math.min(...xs), Math.max(...xs)];
};
