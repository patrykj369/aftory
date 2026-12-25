// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What every pixel would otherwise work out again and again, worked out once
// when the page opens and then only looked up: soft noise for floors and metal,
// the grain of the finished picture, and the tone of the film.
import { ClampToEdgeWrapping, Data3DTexture, DataTexture, LinearFilter, LinearMipmapLinearFilter, NearestFilter, RedFormat, RepeatWrapping, RGBAFormat, UnsignedByteType } from 'three';

/** The same numbers on every visit. */
const random = (seed: number) => () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };

/** Four kinds of soft noise in one tile of 16 by 16 cells that repeats without a seam. */
export function noiseTile() {
  const N = 256, C = 16, r = random(7), at = Array.from({ length: 4 }, () => Float32Array.from({ length: C * C }, r)), out = new Uint8Array(N * N * 4);
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const u = (x / N) * C, v = (y / N) * C, i = Math.floor(u), j = Math.floor(v), a = u - i, b = v - j, f = a * a * (3 - 2 * a), g = b * b * (3 - 2 * b), i1 = (i + 1) % C, j1 = (j + 1) % C;
    for (let k = 0; k < 4; k++) { const c = at[k]!, p = c[j * C + i]!, q = c[j * C + i1]!, s = c[j1 * C + i]!, t = c[j1 * C + i1]!; out[(y * N + x) * 4 + k] = 255 * ((p + (q - p) * f) * (1 - g) + (s + (t - s) * f) * g); }
  }
  const tex = new DataTexture(out, N, N, RGBAFormat, UnsignedByteType);
  tex.wrapS = tex.wrapT = RepeatWrapping; tex.magFilter = LinearFilter; tex.minFilter = LinearMipmapLinearFilter; tex.generateMipmaps = true; tex.anisotropy = 4; tex.needsUpdate = true;
  return tex;
}

/** Film grain, 64 by 64: fine, without clumps, mostly near the middle (a triangle around one half). */
export function grain() {
  const N = 64, n = N * N, r = random(11), v = Float32Array.from({ length: n }, r), rank = Array.from({ length: n }, (_, i) => i);
  // what a point has in common with its neighbours is taken away, then the values are spread evenly again
  for (let pass = 0; pass < 4; pass++) {
    const w = Float32Array.from(v, (c, i) => { const x = i % N, y = (i - x) / N; let s = 0; for (let b = -1; b <= 1; b++) for (let a = -1; a <= 1; a++) s += v[((y + b + N) % N) * N + ((x + a + N) % N)]! * (a && b ? 1 : a || b ? 2 : 4); return c - s / 16; });
    rank.sort((a, b) => w[a]! - w[b]!); rank.forEach((i, k) => { v[i] = (k + 0.5) / n; });
  }
  const out = Uint8Array.from(v, (u) => 255 * (u < 0.5 ? Math.sqrt(u / 2) : 1 - Math.sqrt((1 - u) / 2)));
  const tex = new DataTexture(out, N, N, RedFormat, UnsignedByteType); tex.minFilter = tex.magFilter = NearestFilter; tex.needsUpdate = true;
  return tex;
}

/** The scale the tone is looked up on: 32 steps over 14 stops, dark first (GRADE_F does the reverse). */
export const TONE = { size: 32, floor: 0.002, stops: 13.9657843 } as const;
const PUNCH = 1.6, COLOUR = 1.32;   // more contrast and colour than the neutral look
const DAY_PUNCH = 2.25;             // in a light room dark things have to stay dark
/** AgX (Troy Sobotka), the fitted curve by Benjamin Wrensch: light in, colours of the screen out. */
export function agx(r: number, g: number, b: number, punch = PUNCH): [number, number, number] {
  const f = (v: number) => {
    const x = Math.min(1, Math.max(0, (Math.log2(Math.max(v, 1e-10)) + 12.47393) / 16.5)), a = x * x, q = a * a;
    return Math.max(0, 15.5 * q * a - 40.14 * q * x + 31.96 * q - 6.868 * a * x + 0.4298 * a + 0.1191 * x - 0.00232) ** punch;
  };
  const x = f(0.856627153315983 * r + 0.0951212405381588 * g + 0.0482516061458583 * b), y = f(0.137318972929847 * r + 0.761241990602591 * g + 0.101439036467562 * b), z = f(0.11189821299995 * r + 0.0767994186031903 * g + 0.811302368396859 * b);
  const l = 0.2126 * x + 0.7152 * y + 0.0722 * z, X = l + (x - l) * COLOUR, Y = l + (y - l) * COLOUR, Z = l + (z - l) * COLOUR, one = (v: number) => Math.min(1, Math.max(0, v));
  return [one(1.1271005818144368 * X - 0.11060664309660323 * Y - 0.016493938717834573 * Z), one(-0.1413297634984383 * X + 1.157823702216272 * Y - 0.016493938717834257 * Z), one(-0.14132976349843826 * X - 0.11060664309660294 * Y + 1.2519364065950405 * Z)];
}
export function tone(day = false) {
  const n = TONE.size, out = new Uint8Array(n * n * n * 4), light = Array.from({ length: n }, (_, i) => Math.max(0, 2 ** ((i / (n - 1)) * TONE.stops + Math.log2(TONE.floor)) - TONE.floor));
  let o = 0;
  for (const b of light) for (const g of light) for (const r of light) { const c = agx(r, g, b, day ? DAY_PUNCH : PUNCH); for (let k = 0; k < 3; k++) out[o++] = Math.round(c[k]! * 255); out[o++] = 255; }
  const tex = new Data3DTexture(out, n, n, n);
  tex.format = RGBAFormat; tex.type = UnsignedByteType; tex.minFilter = tex.magFilter = LinearFilter; tex.wrapS = tex.wrapT = tex.wrapR = ClampToEdgeWrapping; tex.needsUpdate = true;
  return tex;
}
