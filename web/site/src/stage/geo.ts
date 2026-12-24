// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The geometry kit of the stage: everything in the set is built from code out of
// a few machined shapes, merged into one buffer per object. Each vertex carries
// its own material (colour, roughness, metalness, surface pattern, light), so an
// object is one draw call however many materials it has. Units are metres, y is
// up and the front of an object faces +z.
import { BufferAttribute, BufferGeometry } from 'three';

/** Surface patterns drawn by the shader (glsl.ts, `pattern`). */
export const PAT = { none: 0, hex: 1, slots: 2, ports: 3, brushed: 4, grain: 5, screen: 6, label: 7 } as const;
/** What a surface emits; the shader decides how it behaves over time. */
export const LIT = { none: 0, idle: 1, state: 2, busy: 3, bar: 4, glow: 5, top: 6, socket: 7, rim: 8, run: 9 } as const;

export interface Mat { c: readonly [number, number, number]; r: number; m: number; p?: number; e?: number; ao?: number }

/** sRGB hex to linear 0..1 */
export const lin = (hex: string): [number, number, number] => {
  const f = (i: number) => { const v = parseInt(hex.slice(i, i + 2), 16) / 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
  return [f(1), f(3), f(5)];
};

export class Geo {
  p: number[] = []; n: number[] = []; uv: number[] = []; c: number[] = []; m: number[] = []; a: number[] = []; ix: number[] = [];
  /** seed of the next light, so neighbours never blink together */
  seed = 1;
  /** number given to round parts (which socket of a module they belong to) */
  part = 0;

  private v(x: number, y: number, z: number, nx: number, ny: number, nz: number, u: number, w: number, mt: Mat, ph: number, ox: number, oy: number) {
    this.p.push(x, y, z); this.n.push(nx, ny, nz); this.uv.push(u, w);
    const ao = mt.ao ?? 1;
    this.c.push(mt.c[0] * ao, mt.c[1] * ao, mt.c[2] * ao, ao);
    this.m.push(mt.r, mt.m, mt.p ?? 0, mt.e ?? 0);
    this.a.push(ph, ox, oy, 0);
    return this.p.length / 3 - 1;
  }

  /** One corner of a box as one of its three faces has it: the face, then the signs of the corner ('z-111'). */
  private corner(k: string, cx: number, cy: number, cz: number, x: number, y: number, z: number, e: number, uo: number, vo: number, mt: Mat, ph: number) {
    const [sx, sy, sz] = k.slice(1).match(/-?1/g)!.map(Number) as [number, number, number], X = cx + sx * (x - e), Y = cy + sy * (y - e), Z = cz + sz * (z - e);
    if (k[0] === 'x') return this.v(cx + sx * x, Y, Z, sx, 0, 0, Z, Y, mt, ph, 0, 0);
    if (k[0] === 'y') return this.v(X, cy + sy * y, Z, 0, sy, 0, X, Z, mt, ph, 0, 0);
    return this.v(X, Y, cz + sz * z, 0, 0, sz, uo + sx * (x - e), vo + sy * (y - e), mt, ph, sx * (x - e), sy * (y - e));
  }

  /** A box with chamfered edges. The normals on the chamfer blend from face to
   *  face, so an edge catches light like a machined, slightly rounded one. */
  box(cx: number, cy: number, cz: number, w: number, h: number, d: number, r: number, mt: Mat, o: { ph?: number; skip?: string; uv?: [number, number] } = {}) {
    const x = w / 2, y = h / 2, z = d / 2, e = Math.min(r, x * 0.49, y * 0.49, z * 0.49);
    const ph = o.ph ?? 0, sk = o.skip ?? '';
    const [uo, vo] = o.uv ?? [cx, cy];
    // a corner is made when a face first asks for it: hidden faces cost nothing
    const id: Record<string, number> = {};
    const at = (k: string) => id[k] ??= this.corner(k, cx, cy, cz, x, y, z, e, uo, vo, mt, ph);
    const q = (a: string, b: string, c: string, dd: string) => {
      const A = at(a), B = at(b), C = at(c), D = at(dd);
      this.ix.push(A, B, C, A, C, D);
    };
    // faces
    for (const s of [-1, 1]) {
      if (!sk.includes(s > 0 ? 'X' : 'x')) q(`x${s}-1-1`, `x${s}1-1`, `x${s}11`, `x${s}-11`);
      if (!sk.includes(s > 0 ? 'Y' : 'y')) q(`y-1${s}-1`, `y-1${s}1`, `y1${s}1`, `y1${s}-1`);
      if (!sk.includes(s > 0 ? 'Z' : 'z')) q(`z-1-1${s}`, `z1-1${s}`, `z11${s}`, `z-11${s}`);
    }
    if (e <= 0) return this;
    // edges and corners
    for (const a of [-1, 1]) for (const b of [-1, 1]) {
      q(`x${a}${b}-1`, `x${a}${b}1`, `y${a}${b}1`, `y${a}${b}-1`);
      q(`x${a}-1${b}`, `x${a}1${b}`, `z${a}1${b}`, `z${a}-1${b}`);
      q(`y-1${a}${b}`, `y1${a}${b}`, `z1${a}${b}`, `z-1${a}${b}`);
      for (const c of [-1, 1]) {
        this.ix.push(at(`x${a}${b}${c}`), at(`y${a}${b}${c}`), at(`z${a}${b}${c}`));
      }
    }
    return this;
  }

  /** A small light facing +z. The shader keeps it at least a pixel wide far away
   *  (and dims it to match), so distant lights shimmer without flickering. */
  led(cx: number, cy: number, z: number, w: number, h: number, e: number, c: readonly [number, number, number] = [1, 1, 1]) {
    const mt: Mat = { c, r: 0.4, m: 0, e }, ph = this.seed++;
    const i = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([sx, sy]) => this.v(cx, cy, z, 0, 0, 1, sx!, sy!, mt, ph, (sx! * w) / 2, (sy! * h) / 2));
    this.ix.push(i[0]!, i[1]!, i[2]!, i[0]!, i[2]!, i[3]!);
    return this;
  }

  /** A solid of revolution around y: profile points [radius, y] from bottom to top. */
  lathe(cx: number, cz: number, prof: readonly (readonly [number, number])[], mt: Mat, seg = 64, crease = 0.6) {
    // split the profile where it turns sharply, so rims stay crisp
    const runs: (readonly [number, number])[][] = [[prof[0]!]];
    for (let i = 1; i < prof.length; i++) {
      const a = prof[i - 1]!, b = prof[i]!, c = prof[i + 1];
      runs[runs.length - 1]!.push(b);
      if (c) {
        const t0 = Math.atan2(b[1] - a[1], b[0] - a[0]), t1 = Math.atan2(c[1] - b[1], c[0] - b[0]);
        if (Math.abs(Math.atan2(Math.sin(t1 - t0), Math.cos(t1 - t0))) > crease) runs.push([b]);
      }
    }
    for (const run of runs) {
      if (run.length < 2) continue;
      const base = this.p.length / 3;
      run.forEach(([rad, y], i) => {
        const a = run[Math.max(0, i - 1)]!, b = run[Math.min(run.length - 1, i + 1)]!;
        const dr = b[0] - a[0], dy = b[1] - a[1], l = Math.hypot(dr, dy) || 1;
        for (let k = 0; k <= seg; k++) {
          const t = (k / seg) * Math.PI * 2, cs = Math.cos(t), sn = Math.sin(t);
          this.v(cx + cs * rad, y, cz + sn * rad, (cs * dy) / l, -dr / l, (sn * dy) / l, cs * rad, sn * rad, mt, this.part, 0, 0);
        }
      });
      for (let i = 0; i < run.length - 1; i++) for (let k = 0; k < seg; k++) {
        const a = base + i * (seg + 1) + k, b = a + 1, c = a + seg + 1, d = c + 1;
        this.ix.push(a, c, b, b, c, d);
      }
    }
    return this;
  }

  /** A plate with rounded corners and rounded edges: w by h, thickness d.
   *  `flat` lies on the floor plane (h runs along z), otherwise it stands facing +z. */
  slab(cx: number, cy: number, cz: number, w: number, h: number, d: number, corner: number, edge: number, mt: Mat, o: { flat?: boolean; face?: Mat; seg?: number } = {}) {
    const R = Math.min(corner, w / 2, h / 2), e = Math.min(edge, d / 2, R), seg = o.seg ?? 7, pts: [number, number, number, number][] = [];
    [[1, 1, 0], [-1, 1, 1], [-1, -1, 2], [1, -1, 3]].forEach(([sx, sy, q]) => {
      for (let i = 0; i <= seg; i++) {
        const t = ((q! + i / seg) * Math.PI) / 2, c = Math.cos(t), s = Math.sin(t);
        pts.push([sx! * (w / 2 - R) + c * R, sy! * (h / 2 - R) + s * R, c, s]);
      }
    });
    const n = pts.length, put = (x: number, y: number, z: number, nx: number, ny: number, nz: number, m: Mat) =>
      (o.flat ? this.v(cx + x, cy + z, cz - y, nx, nz, -ny, x, y, m, 0, 0, 0) : this.v(cx + x, cy + y, cz + z, nx, ny, nz, x, y, m, 0, 0, 0));
    // rings from the front face over the rounded edge to the back face
    const rings: number[][] = [], steps = e > 0.004 ? 3 : 1;
    const ring = (inset: number, z: number, k: number, nz: number, m: Mat) => rings.push(pts.map(([x, y, c, s]) => put(x - c * inset, y - s * inset, z, c * k, s * k, nz, m)));
    for (const f of [1, -1]) {
      const rs = Array.from({ length: steps + 1 }, (_, i) => (i / steps) * (Math.PI / 2));
      for (const a of f > 0 ? rs : rs.reverse()) ring(e * (1 - Math.sin(a)), f * (d / 2 - e * (1 - Math.cos(a))), Math.sin(a), f * Math.cos(a), mt);
    }
    for (let r = 0; r < rings.length - 1; r++) for (let i = 0; i < n; i++) {
      const [a, b, c, q] = [rings[r]![i]!, rings[r]![(i + 1) % n]!, rings[r + 1]![i]!, rings[r + 1]![(i + 1) % n]!];
      this.ix.push(a, b, c, b, q, c);
    }
    for (const [r, f] of [[0, 1], [rings.length - 1, -1]] as const) {
      const m = f > 0 ? o.face ?? mt : mt, mid = put(0, 0, (f * d) / 2, 0, 0, f, m), rim = pts.map(([x, y, c, s]) => put(x - c * e, y - s * e, (f * d) / 2, 0, 0, f, m));
      void r;
      for (let i = 0; i < n; i++) this.ix.push(mid, rim[i]!, rim[(i + 1) % n]!);
    }
    return this;
  }

  /** Everything added by `make`, built around the y axis, is laid so that its top
   *  faces +z, and moved to (x, y, z). */
  facing(x: number, y: number, z: number, make: () => void) {
    const from = this.p.length; make();
    for (let i = from; i < this.p.length; i += 3) {
      const [a, b, c] = [this.p[i]!, this.p[i + 1]!, this.p[i + 2]!]; this.p[i] = a + x; this.p[i + 1] = y - c; this.p[i + 2] = b + z;
      const [d, e, f] = [this.n[i]!, this.n[i + 1]!, this.n[i + 2]!]; this.n[i] = d; this.n[i + 1] = -f; this.n[i + 2] = e;
    }
    return this;
  }

  /** Turns everything added by `make` around the upright axis and moves it. */
  placed(x: number, y: number, z: number, ry: number, make: () => void) {
    const from = this.p.length, c = Math.cos(ry), s = Math.sin(ry); make();
    for (let i = from; i < this.p.length; i += 3) {
      const [a, b, d] = [this.p[i]!, this.p[i + 1]!, this.p[i + 2]!]; this.p[i] = a * c + d * s + x; this.p[i + 1] = b + y; this.p[i + 2] = -a * s + d * c + z;
      const [e, f] = [this.n[i]!, this.n[i + 2]!]; this.n[i] = e * c + f * s; this.n[i + 2] = -e * s + f * c;
    }
    return this;
  }

  /** A closed bar with a rounded cross-section, swept along an outline in the
   *  upright plane: `at(t)` gives the middle line (x, y), its outward normal and the bar's width there.
   *  With `once` the pattern counts the way around from 0 to 1, otherwise there and back (no seam). */
  loop(at: (t: number) => readonly [x: number, y: number, nx: number, ny: number, w: number], depth: number, edge: number, mt: Mat, o: { seg?: number; inner?: Mat; once?: boolean } = {}) {
    const seg = o.seg ?? 96, sec: [number, number, number, number, number][] = [];
    // cross-section: corners of the rounded rectangle, each as (side ±1, front ±1, angle)
    const D = depth / 2; let across = 0; const at0 = [0, 0], run: number[] = [];
    for (const [sx, sz, q] of [[1, 1, 0], [-1, 1, 1], [-1, -1, 2], [1, -1, 3]] as const) for (let i = 0; i <= 4; i++) { const a = ((q + i / 4) * Math.PI) / 2; sec.push([sx, sz, Math.cos(a), Math.sin(a), q]); }
    const S = sec.length, base = this.p.length / 3, w0 = at(0)[4] / 2;
    // the way around the section, so a pattern runs evenly over its sides
    sec.forEach(([sx, sz, c, s], i) => { const a = sx * (w0 - edge) + c * edge, b = sz * (D - edge) + s * edge; if (i) across += Math.hypot(a - at0[0]!, b - at0[1]!); at0[0] = a; at0[1] = b; run.push(across); });
    for (let k = 0; k <= seg; k++) {
      const [x, y, nx, ny, w] = at(k / seg), W = w / 2;
      for (const [i, [sx, sz, c, s]] of sec.entries()) {
        const off = sx * (W - edge) + c * edge, z = sz * (D - edge) + s * edge, inside = o.inner && c < -0.7;
        this.v(x + nx * off, y + ny * off, z, nx * c, ny * c, s, o.once ? k / seg : 1 - Math.abs((k / seg) * 2 - 1), run[i]!, inside ? o.inner! : mt, 0, 0, 0);
      }
    }
    for (let k = 0; k < seg; k++) for (let i = 0; i < S; i++) {
      const a = base + k * S + i, b = base + k * S + ((i + 1) % S), c = a + S, d = b + S;
      this.ix.push(a, b, c, b, d, c);
    }
    return this;
  }

  build(): BufferGeometry {
    const g = new BufferGeometry();
    const n = this.p.length / 3, { p, n: nn, ix } = this;
    // every triangle faces the way its normals point
    for (let t = 0; t < ix.length; t += 3) {
      const [a, b, c] = [ix[t]! * 3, ix[t + 1]! * 3, ix[t + 2]! * 3];
      const ux = p[b]! - p[a]!, uy = p[b + 1]! - p[a + 1]!, uz = p[b + 2]! - p[a + 2]!, vx = p[c]! - p[a]!, vy = p[c + 1]! - p[a + 1]!, vz = p[c + 2]! - p[a + 2]!;
      const d = (uy * vz - uz * vy) * (nn[a]! + nn[b]! + nn[c]!) + (uz * vx - ux * vz) * (nn[a + 1]! + nn[b + 1]! + nn[c + 1]!) + (ux * vy - uy * vx) * (nn[a + 2]! + nn[b + 2]! + nn[c + 2]!);
      if (d < 0) { const k = ix[t + 1]!; ix[t + 1] = ix[t + 2]!; ix[t + 2] = k; }
    }
    const n4 = new Int8Array(n * 4);
    for (let i = 0; i < n; i++) for (let k = 0; k < 3; k++) n4[i * 4 + k] = Math.round(nn[i * 3 + k]! * 127);
    g.setAttribute('position', new BufferAttribute(new Float32Array(this.p), 3));
    g.setAttribute('normal', new BufferAttribute(n4, 4, true));
    g.setAttribute('uv', new BufferAttribute(new Float32Array(this.uv), 2));
    // colours are stored as square roots: 8 bits then keep the dark tones apart
    g.setAttribute('aCol', new BufferAttribute(new Uint8Array(this.c.map((v) => Math.round(Math.sqrt(Math.min(1, v)) * 255))), 4, true));
    g.setAttribute('aMat', new BufferAttribute(new Uint8Array(this.m.map((v, i) => Math.round(i % 4 < 2 ? v * 255 : v * 10))), 4, true));
    g.setAttribute('aAux', new BufferAttribute(new Float32Array(this.a), 4));
    g.setIndex(new BufferAttribute(n > 65535 ? new Uint32Array(this.ix) : new Uint16Array(this.ix), 1));
    g.computeBoundingSphere();
    return g;
  }
}
