// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi on the stage: the canonical body in the round, with the flat face drawn on
// it. The face reacts to events and time, never to an installation's state.
import { BufferAttribute, BufferGeometry, CanvasTexture, Color, Mesh, Vector3, type ShaderMaterial } from 'three';
import { AFI_F, AFI_V } from './glsl';
import { afi } from './models';
import type { Engine } from './engine';
import source from '../../../../assets/mascot/afi.json';

export type Mood = 'idle' | 'sleep' | 'happy' | 'focus' | 'shock' | 'wink' | 'sad' | 'sus';
type Part = [tag: string, attrs: Record<string, string>];
const FACES = source.faces as unknown as Record<Mood, Part[]>;
const SIZE = 512;
let body: BufferGeometry | null = null;

function shape() {
  const A = afi(), g = new BufferGeometry();
  g.setAttribute('position', new BufferAttribute(new Float32Array(A.pos), 3)); g.setAttribute('uv', new BufferAttribute(new Float32Array(A.uv), 2)); g.setIndex(A.ix); g.computeVertexNormals();
  // one smooth surface across the seam of the front and back halves
  const N = g.getAttribute('normal') as BufferAttribute, half = A.pos.length / 6, v = new Vector3();
  for (let k = 0; k < A.n; k++) {
    const i = A.weld + k, j = half + A.weld + k;
    v.set(N.getX(i) + N.getX(j), N.getY(i) + N.getY(j), N.getZ(i) + N.getZ(j)).normalize();
    N.setXYZ(i, v.x, v.y, v.z); N.setXYZ(j, v.x, v.y, v.z);
  }
  return g;
}

export class Afi {
  readonly mesh: Mesh;
  private tex: CanvasTexture; private ctx: CanvasRenderingContext2D; private m: ShaderMaterial;
  private key = ''; private base: number;
  private blinkAt = 2.4; private look: [number, number] = [0, 0];
  /** where Afi stands, how tall it is and which way it faces (radians) */
  constructor(e: Engine, at: readonly [number, number, number], private size: number, private ry: number) {
    const c = document.createElement('canvas'); c.width = c.height = SIZE;
    this.ctx = c.getContext('2d')!; this.tex = new CanvasTexture(c); this.tex.anisotropy = 8;
    this.m = e.material(AFI_V, AFI_F, { uFace: { value: this.tex }, uBody: { value: new Color('#80b5ff') }, uWake: { value: 1 } });
    this.mesh = new Mesh(body ??= shape(), this.m);
    this.base = at[1]; this.mesh.position.set(...at); this.mesh.scale.setScalar(size); this.mesh.rotation.y = ry;
  }

  /** `at` in the set is looked at (null: straight ahead); `wake` 0 asleep to 1 awake; `hop` metres off the ground. */
  update(t: number, dt: number, mood: Mood, at: readonly [number, number, number] | null, wake = 1, hop = 0) {
    const p = this.mesh.position, m = this.mesh;
    let yaw = 0, pitch = 0;
    if (at) {
      const dx = at[0] - p.x, dy = at[1] - (p.y + this.size * 0.55), dz = at[2] - p.z;
      yaw = Math.atan2(Math.sin(Math.atan2(dx, dz) - this.ry), Math.cos(Math.atan2(dx, dz) - this.ry)); pitch = Math.atan2(dy, Math.hypot(dx, dz));
    }
    const k = 1 - Math.exp(-dt * 7), lim = (v: number, a: number) => Math.max(-a, Math.min(a, v));
    this.look[0] += (lim(yaw, 1.15) - this.look[0]) * k; this.look[1] += (lim(pitch, 0.6) - this.look[1]) * k;
    const [a, b] = this.look, breath = Math.sin(t * (mood === 'sleep' ? 1.3 : 2.1)) * (mood === 'sleep' ? 0.018 : 0.009);
    // squash and stretch keep the volume; a hop leans on them
    const s = 1 + breath + hop * 0.35;
    m.scale.set(this.size / Math.sqrt(s), this.size * s, this.size / Math.sqrt(s)); m.position.y = this.base + hop * this.size;
    m.rotation.set(-b * 0.22, this.ry + a * 0.55, Math.sin(t * 0.9) * 0.012);
    this.m.uniforms.uWake!.value = wake;
    // a blink every few seconds, never on a beat
    let lid = 1;
    if (mood !== 'sleep') {
      const x = t - this.blinkAt;
      if (x > 0.2) this.blinkAt = t + 2.4 + ((Math.sin(t * 91.7) * 43758.5) % 1 + 1) * 1.9;
      else if (x > 0) lid = Math.max(0.08, Math.abs(1 - x / 0.1));
    }
    this.draw(mood, a * 13, -b * 9, lid);
  }
  /** Stand at this height from now on. */
  stand(y: number) { this.base = y; }

  private draw(mood: Mood, ox: number, oy: number, lid: number) {
    const q = (v: number, n: number) => Math.round(v * n) / n, key = `${mood}|${q(ox, 4)}|${q(oy, 4)}|${q(lid, 12)}`;
    if (key === this.key) return;
    this.key = key;
    const x = this.ctx, k = SIZE / 160;
    x.setTransform(1, 0, 0, 1, 0, 0); x.clearRect(0, 0, SIZE, SIZE); x.setTransform(k, 0, 0, k, q(ox, 4) * k, q(oy, 4) * k); x.fillStyle = x.strokeStyle = '#000';
    // the eyes close towards their own middle
    x.translate(0, 82); x.scale(1, lid); x.translate(0, -82);
    for (const [tag, a] of FACES[mood]) {
      if (tag === 'path') {
        const p = new Path2D(a.d!);
        if (a.stroke) { x.lineWidth = Number(a['stroke-width']); x.lineCap = 'round'; x.stroke(p); } else x.fill(p);
      } else {
        x.beginPath();
        if (tag === 'rect') x.roundRect(Number(a.x), Number(a.y), Number(a.width), Number(a.height), Number(a.rx)); else x.ellipse(Number(a.cx), Number(a.cy), Number(a.rx ?? a.r), Number(a.ry ?? a.r), 0, 0, 7);
        x.fill();
      }
    }
    this.tex.needsUpdate = true;
  }
}
