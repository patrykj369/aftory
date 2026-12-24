// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Parts both worlds of the stage are put together from: rows of instances with a
// state light each, light paths in the floor, lit screens, and sparks.
import { BufferAttribute, BufferGeometry, DynamicDrawUsage, InstancedBufferAttribute, InstancedMesh, Matrix4, Mesh, PlaneGeometry, Quaternion, ShaderMaterial, Vector2, Vector3, Vector4, type Texture } from 'three';
import { Engine } from './engine';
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

export const solid = (e: Engine) => e.material(SOLID_V, SOLID_F, {
  uState: { value: new Vector4(...GLOW.off) }, uPath: { value: new Vector4(0.2, 0.47, 1, 0) }, uGain: { value: 1 }, uTop: { value: 0 }, uGhost: { value: 1 },
  uSock: { value: [0, 1, 2, 3].map(() => new Vector4(...GLOW.off)) },
});

/** Many copies of one object, each with its own state light. */
export class Row {
  readonly mesh: InstancedMesh;
  private state: InstancedBufferAttribute;
  constructor(geo: BufferGeometry, m: ShaderMaterial, readonly at: readonly (readonly [x: number, z: number, ry: number])[], y = 0) {
    const g = geo.clone(), n = at.length;
    this.mesh = new InstancedMesh(g, m, n);
    this.state = new InstancedBufferAttribute(new Float32Array(n * 4), 4); this.state.setUsage(DynamicDrawUsage);
    const seed = new InstancedBufferAttribute(new Float32Array(n * 4), 4), M = new Matrix4(), q = new Quaternion(), one = new Vector3(1, 1, 1), p = new Vector3(), up = new Vector3(0, 1, 0);
    at.forEach(([x, z, ry], i) => {
      this.mesh.setMatrixAt(i, M.compose(p.set(x, y, z), q.setFromAxisAngle(up, ry), one));
      const h = Math.abs(Math.sin(x * 12.9 + z * 78.2) * 43758.5) % 1;
      seed.setXYZW(i, h * 100, h, 0, 0);
    });
    g.setAttribute('iState', this.state); g.setAttribute('iSeed', seed);
    this.mesh.computeBoundingSphere();
  }
  /** Sets the light of every copy. */
  each(f: (x: number, z: number, i: number, out: number[]) => void) {
    const a = this.state.array as Float32Array, o = [0, 0, 0, 0];
    this.at.forEach(([x, z], i) => { f(x, z, i, o); a.set(o, i * 4); });
    this.state.needsUpdate = true;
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
    const m = e.material(SCREEN_V, SCREEN_F, { uMap: { value: tex }, uGain: { value: o.gain ?? 1.5 }, uOn: { value: 1 }, uWipe: { value: -1 }, uMask: { value: o.mask ? 1 : 0 }, uCrop: { value: new Vector4(...(o.crop ?? [0, 0, 1, 1])) }, uTintC: { value: new Vector3(1, 1, 1) } });
    this.u = m.uniforms; this.mesh = new Mesh(new PlaneGeometry(w, h), m);
  }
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
