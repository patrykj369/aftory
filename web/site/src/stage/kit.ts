// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Parts both worlds of the stage are put together from: rows of instances with a
// state light each, light paths in the floor, lit screens, and sparks.
import {
  BufferAttribute, BufferGeometry, DynamicDrawUsage, Frustum, InstancedBufferAttribute, InstancedMesh, Matrix4, Mesh, PlaneGeometry, Quaternion, ShaderMaterial, Sphere, Vector2, Vector3, Vector4,
  type PerspectiveCamera, type Texture,
} from 'three';
import { Engine, ONLY } from './engine';
import { PATH_F, FLAT_V, SCREEN_F, SCREEN_V, SOLID_F, SOLID_V, SPARK_F, SPARK_V } from './glsl';
import type { NodeState } from '../demo/ledger';

/** Light of a state: colour (linear) and level. Always shown with an icon and a word beside it. */
export type Glow = readonly [r: number, g: number, b: number, level: number];
export const GLOW: Record<NodeState | 'off', Glow> = {
  off: [0.2, 0.42, 1, 0],
  unknown: [0.2, 0.26, 0.38, 0.05],
  pending: [0.07, 0.2, 1, 0.46],
  fixed: [0.2, 0.47, 1, 1],
  affected: [1, 1, 1, 1],
  stale: [0.3, 0.36, 0.47, 0.42],
  conflict: [0.3, 0.36, 0.47, 0.42],
};
export const blend = (a: Glow, b: Glow, t: number, out: number[]) => { for (let i = 0; i < 4; i++) out[i] = a[i]! + (b[i]! - a[i]!) * t; return out; };

/** `whole`: it stands on the floor and never fades, so the graphics card may skip what it hides. */
export const solid = (e: Engine, whole = false) => e.material(SOLID_V, SOLID_F, {
  uState: { value: new Vector4(...GLOW.off) }, uPath: { value: new Vector4(0.2, 0.47, 1, 0) }, uGain: { value: 1 }, uTop: { value: 0 }, uRun: { value: 1 }, uGhost: { value: 1 },
  uSock: { value: [0, 1, 2, 3].map(() => new Vector4(...GLOW.off)) },
}, whole ? { defines: { WHOLE: '' } } : {});

export type Spot = readonly [x: number, z: number, ry: number];
/** Copies of one object: a place, a state light (colour, level) and a seed each. */
function copies(geo: BufferGeometry, m: ShaderMaterial, n: number) {
  // the shape itself is shared, only what differs from copy to copy is new
  const g = new BufferGeometry(), extra = () => { const a = new InstancedBufferAttribute(new Float32Array(n * 4), 4); a.setUsage(DynamicDrawUsage); return a; };
  for (const k in geo.attributes) g.setAttribute(k, geo.attributes[k]!);
  g.setIndex(geo.index); g.boundingSphere = geo.boundingSphere;
  const mesh = new InstancedMesh(g, m, n), light = extra(), seed = extra();
  g.setAttribute('iState', light); g.setAttribute('iSeed', seed);
  return { mesh, light, seed };
}
const seedOf = (x: number, z: number) => Math.abs(Math.sin(x * 12.9 + z * 78.2) * 43758.5) % 1;
const stand = (() => { const q = new Quaternion(), one = new Vector3(1, 1, 1), p = new Vector3(), up = new Vector3(0, 1, 0); return (M: Matrix4, x: number, y: number, z: number, ry: number) => M.compose(p.set(x, y, z), q.setFromAxisAngle(up, ry), one); })();

/** Things in a row that never change. */
export function row(geo: BufferGeometry, m: ShaderMaterial, at: readonly Spot[], y = 0) {
  const c = copies(geo, m, at.length), M = new Matrix4();
  at.forEach(([x, z, ry], i) => { c.mesh.setMatrixAt(i, stand(M, x, y, z, ry)); const h = seedOf(x, z); c.seed.setXYZW(i, h * 100, h, 0, 0); });
  c.mesh.computeBoundingSphere();
  return c.mesh;
}

/** From how many pixels a metre each next level of detail is worth drawing; the last two have edges that catch
 *  the light, finer than a frame draws them: the frames together show them. */
const WORTH = [36, 95, 210, 420];
type Batch = ReturnType<typeof copies> & { n: number };
/** The racks of the hall. Every picture shows only those inside it, the nearest
 *  first, and each no finer than it can be seen; the floor's mirror, which is
 *  soft anyway, never needs the finest. */
export class Racks {
  readonly meshes: InstancedMesh[] = [];
  private light: Float32Array; private place: Float32Array; private seed: Float32Array;
  /** level → kind → copies, for the picture and for the mirror */
  private sets: Batch[][][];
  /** the level each rack had last: near a border it keeps it, so that nothing flickers */
  private had: Uint8Array[]; private far: Float32Array; private order: number[] = [];
  private view = new Frustum(); private pv = new Matrix4(); private ball = new Sphere(new Vector3(), 1.22);

  /** `shapes`: level → kinds of racks, plainest first; `shown`: how many of the racks the floor shows. */
  constructor(shapes: readonly (readonly BufferGeometry[])[], m: ShaderMaterial, readonly at: readonly Spot[], private shown: number) {
    const n = at.length, M = new Matrix4();
    this.light = new Float32Array(n * 4); this.seed = new Float32Array(n); this.place = new Float32Array(n * 16); this.far = new Float32Array(n);
    this.had = [new Uint8Array(n), new Uint8Array(n)];
    at.forEach(([x, z, ry], i) => { stand(M, x, 0, z, ry).toArray(this.place, i * 16); this.seed[i] = seedOf(x, z); });
    this.sets = [shapes, shapes.slice(0, 3)].map((levels, mirror) => levels.map((kinds, l) => kinds.map((g) => {
      const b = { ...copies(g, m, mirror ? shown : n), n: 0 };
      b.mesh.instanceMatrix.setUsage(DynamicDrawUsage); b.mesh.frustumCulled = false; b.mesh.layers.set(mirror ? ONLY.mirror : ONLY.picture);
      // the finest are the nearest: drawn first, they hide what stands behind them
      b.mesh.renderOrder = -l; this.meshes.push(b.mesh);
      return b;
    })));
  }
  /** Sets the light of the racks from..to. */
  each(from: number, to: number, f: (x: number, z: number, i: number, out: number[]) => void) {
    const o = [0, 0, 0, 0];
    for (let i = from; i < to; i++) { const [x, z] = this.at[i]!; f(x, z, i, o); for (let k = 0; k < 4; k++) this.light[i * 4 + k] = o[k]!; }
  }
  /** Chooses what one picture shows. `pix`: size of a pixel one metre away, `fine`: of the finest detail;
   *  `finest`: the level to stop at; `behind`: racks that something hides from here, drawn as plainly as possible. */
  arrange(mirror: 0 | 1, cam: PerspectiveCamera, eye: Vector3, pix: number, fine: number, finest: number, behind?: (x: number, z: number) => boolean) {
    const { far, had, order, ball } = this, set = this.sets[mirror]!, last = had[mirror]!, n = mirror ? this.shown : this.at.length;
    this.view.setFromProjectionMatrix(this.pv.multiplyMatrices(cam.projectionMatrix, cam.matrixWorldInverse));
    order.length = 0;
    for (let i = 0; i < n; i++) {
      const [x, z] = this.at[i]!;
      ball.center.set(x, 1, z);
      if (!this.view.intersectsSphere(ball)) continue;
      far[i] = Math.hypot(x - eye.x, 1 - eye.y, z - eye.z); order.push(i);
    }
    order.sort((a, b) => far[a]! - far[b]!);
    for (const kinds of set) for (const b of kinds) b.n = 0;
    for (const i of order) {
      const [x, z] = this.at[i]!, near = 1 / Math.max(0.4, far[i]! - 0.5), was = last[i]!; let l = 0;
      if (!behind?.(x, z)) while (l < finest && near / (l < 2 ? pix : fine) > WORTH[l]! * (was > l ? 0.94 : 1.06)) l++;
      last[i] = l;
      const kinds = set[l]!, b = kinds[i % kinds.length]!, k = b.n++, M = b.mesh.instanceMatrix.array, L = b.light.array, S = b.seed.array;
      for (let j = 0; j < 16; j++) M[k * 16 + j] = this.place[i * 16 + j]!;
      for (let j = 0; j < 4; j++) L[k * 4 + j] = this.light[i * 4 + j]!;
      S[k * 4] = this.seed[i]! * 100; S[k * 4 + 1] = this.seed[i]!;
    }
    for (const kinds of set) for (const b of kinds) {
      b.mesh.count = b.n; b.mesh.visible = b.n > 0;
      if (b.n) for (const a of [b.mesh.instanceMatrix, b.light, b.seed]) { a.clearUpdateRanges(); a.addUpdateRange(0, b.n * a.itemSize); a.needsUpdate = true; }
    }
  }
}

/** A light set into the floor along a line with rounded corners. */
export class Path {
  readonly mesh: Mesh; readonly length: number;
  private u: ShaderMaterial['uniforms'];
  private line: Vector2[] = []; private at: number[] = [0];
  constructor(e: Engine, pts: readonly (readonly [x: number, z: number])[], radius = 0.6, width = 0.012) {
    const P = pts.map(([x, z]) => new Vector2(x, z));
    P.forEach((p, i) => {
      if (!i || i === P.length - 1 || !radius) { this.line.push(p); return; }
      const a = P[i - 1]!.clone().sub(p), b = P[i + 1]!.clone().sub(p), r = Math.min(radius, a.length() / 2, b.length() / 2);
      const s = p.clone().add(a.setLength(r)), t = p.clone().add(b.setLength(r));
      for (let k = 0; k <= 12; k++) { const x = k / 12, y = 1 - x; this.line.push(new Vector2(y * y * s.x + 2 * y * x * p.x + x * x * t.x, y * y * s.y + 2 * y * x * p.y + x * x * t.y)); }
    });
    const pos: number[] = [], uv: number[] = [], ix: number[] = [], W = 0.5; let L = 0;
    const n = this.line.length, ring = this.line[0]!.distanceTo(this.line[n - 1]!) < 1e-6;
    this.line.forEach((p, i) => {
      if (i) { L += p.distanceTo(this.line[i - 1]!); this.at.push(L); }
      const d = (this.line[i + 1] ?? (ring ? this.line[1]! : p)).clone().sub(this.line[i - 1] ?? (ring ? this.line[n - 2]! : p)).normalize();
      pos.push(p.x - d.y * W, 0.002, p.y + d.x * W, p.x + d.y * W, 0.002, p.y - d.x * W); uv.push(L, W, L, -W);
      if (i) { const a = (i - 1) * 2; ix.push(a, a + 1, a + 2, a + 1, a + 3, a + 2); }
    });
    this.length = L;
    const g = new BufferGeometry(); g.setAttribute('position', new BufferAttribute(new Float32Array(pos), 3)); g.setAttribute('uv', new BufferAttribute(new Float32Array(uv), 2)); g.setIndex(ix);
    const m = e.material(FLAT_V, PATH_F, { uLine: { value: new Vector4(0.2, 0.47, 1, 0.5) }, uReach: { value: new Vector2(-1, 999) }, uPulse: { value: [0, 1, 2, 3].map(() => new Vector4()) }, uW: { value: width } }, { ...Engine.glowing, side: 2 });
    this.u = m.uniforms; this.mesh = new Mesh(g, m); this.mesh.renderOrder = 5;
  }
  level(v: number) { (this.u.uLine!.value as Vector4).w = v; }
  /** lit between these two places, in metres along the line */
  reach(a: number, b: number) { (this.u.uReach!.value as Vector2).set(a, b); }
  /** A travelling light: place on the line, length of its tail (negative: it runs back), strength, 0 blue to 1 white. */
  pulse(i: number, at: number, tail: number, k: number, white: number) { (this.u.uPulse!.value as Vector4[])[i]!.set(at, tail, k, white); }
  /** The point `s` metres along the line. */
  point(s: number, out: Vector3) {
    let i = 1; while (i < this.at.length - 1 && this.at[i]! < s) i++;
    const a = this.line[i - 1]!, b = this.line[i]!, k = Math.min(1, Math.max(0, (s - this.at[i - 1]!) / (this.at[i]! - this.at[i - 1]! || 1)));
    return out.set(a.x + (b.x - a.x) * k, 0.02, a.y + (b.y - a.y) * k);
  }
}

/** A lit screen showing `tex`. */
export class Lit {
  readonly mesh: Mesh; readonly u: ShaderMaterial['uniforms'];
  constructor(e: Engine, tex: Texture, w: number, h: number, o: { gain?: number; mask?: boolean; crop?: readonly [number, number, number, number] } = {}) {
    const m = e.material(SCREEN_V, SCREEN_F, { uMap: { value: tex }, uGain: { value: o.gain ?? 1.5 }, uOn: { value: 1 }, uWipe: { value: -1 }, uMask: { value: o.mask ? 1 : 0 }, uCrop: { value: new Vector4(...(o.crop ?? [0, 0, 1, 1])) }, uTintC: { value: new Vector3(1, 1, 1) },
      uBase: { value: new Vector3(0.003, 0.007, 0.0176) }, uShake: { value: new Vector3() }, uRow: { value: [0, 1, 2, 3].map(() => new Vector4()) }, uVeil: { value: [new Vector4(), new Vector4()] }, uHide: { value: new Vector2() },
    });
    this.u = m.uniforms; this.mesh = new Mesh(new PlaneGeometry(w, h), m);
  }
  /** Row i lights up: its edges as parts of the picture's height from the top, how much, 0 blue to 1 pale. */
  row(i: number, top: number, bottom: number, k: number, pale = 0) { (this.u.uRow!.value as Vector4[])[i]!.set(1 - bottom, 1 - top, k, pale); }
  /** A part that is not written yet: its box as parts of the picture from the top left, and how much of it is hidden. */
  veil(i: 0 | 1, x0: number, y0: number, x1: number, y1: number, k: number) { (this.u.uVeil!.value as Vector4[])[i]!.set(x0, 1 - y1, x1, 1 - y0); (this.u.uHide!.value as Vector2).setComponent(i, k); }
  place(x: number, y: number, z: number, ry = 0, rx = 0) { this.mesh.position.set(x, y, z); this.mesh.rotation.set(rx, ry, 0, 'YXZ'); return this; }
}

/** A soft light in space; `ring` 0..1 lets a circle run out of it. */
export class Spark {
  readonly mesh: Mesh; private u: ShaderMaterial['uniforms'];
  constructor(e: Engine, size: number) {
    const m = e.material(SPARK_V, SPARK_F, { uAt: { value: new Vector4() }, uSize: { value: size }, uTint: { value: new Vector4(0.3, 0.56, 1, 0) } }, { ...Engine.glowing, depthTest: false });
    this.u = m.uniforms; this.mesh = new Mesh(new PlaneGeometry(2, 2), m); this.mesh.frustumCulled = false; this.mesh.renderOrder = 8; this.mesh.visible = false;
  }
  show(at: readonly [number, number, number] | Vector3, k: number, tint: readonly [number, number, number] = [0.3, 0.56, 1], ring = 0) {
    this.mesh.visible = k > 0.002;
    const p = at instanceof Vector3 ? at : null;
    (this.u.uAt!.value as Vector4).set(p ? p.x : (at as readonly number[])[0]!, p ? p.y : (at as readonly number[])[1]!, p ? p.z : (at as readonly number[])[2]!, k); (this.u.uTint!.value as Vector4).set(...tint, ring);
  }
}
