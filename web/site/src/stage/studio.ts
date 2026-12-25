// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The studio: the release as a machined block, evidence as seals that dock into
// it, and Aftory's own views on screens beside them. The four chapters of the
// product, the integrations, the licence's zero and the finale stand along one
// dark floor; the camera travels from one to the next.
import { BackSide, BoxGeometry, Mesh, PlaneGeometry, Scene, Vector3, Vector4, type BufferGeometry, type Object3D } from 'three';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { Afi } from './afi';
import { ONLY, type Engine, type Look, type World } from './engine';
import { FLAT_V, FLOOR_F, SKY_F } from './glsl';
import { GLOW, Lit, Path, Spark, solid, type Glow } from './kit';
import { CABINET, MODULE, NODE, PLACES, PLAQUE, SEAL, SERVICES, cabinet, nodeBlock, panel, plaque, releaseModule, seal, service, zero } from './models';
import { orbit, setup, shadeFor, type Part, type Tag } from './part';
import { CAMPAIGN, FACE, LABEL, MARK, RECORD, RELEASE, Screen, TREE, campaignView, labelView, markView, plaqueView, recordView, releaseView, treeView } from './screens';
import { mix, seg, smooth, type Shot, type V3 } from './shots';

const M = 9, K = 18.4, O = 34, Z = 50, F = 66, W = 82;       // where each scene stands along the floor
const NODES: NodeState[] = ['fixed', 'affected', 'stale', 'unknown'];
const PW = 2.7, PH = 1.62, RH = 2.7 * (500 / 800), CW = 1.86, CH = 1.86 * (700 / 560);
const local = (x: number, y: number, z: number, at: V3, ry: number): V3 => [at[0] + x * Math.cos(ry) + z * Math.sin(ry), at[1] + y, at[2] - x * Math.sin(ry) + z * Math.cos(ry)];

export const CHAPTERS: readonly (readonly [number, number])[] = [[-0.04, 0.215], [0.262, 0.468], [0.508, 0.722], [0.772, 1.04]];
export const FEATURES: readonly Shot[] = [
  { u: -0.2, at: [-1.5, 0.82, 0.7], az: -46, el: 12, w: 3.3, h: 1.9, fov: 28, text: true, blur: 0.6 },
  { u: 0, at: [-1.5, 0.82, 0.7], az: -27, el: 7, w: 2.75, h: 1.5, fov: 28, text: true, blur: 0.7 },
  { u: 0.05, at: [-1.38, 0.86, 0.66], az: -13, el: 6, w: 2.9, h: 1.65, fov: 28, text: true, blur: 0.6 },
  { u: 0.12, at: [0, 1.42, -0.1], az: 9, el: 6, w: 6.2, h: 3.1, fov: 30, text: true, blur: 0.25, tall: { w: 5.7 } },
  { u: 0.215, at: [0, 1.45, -0.1], az: -7, el: 5, w: 5.9, h: 3, fov: 30, text: true, blur: 0.25, tall: { w: 5.6 } },
  { u: 0.285, at: [M + 0.1, 1.42, -0.1], az: -26, el: 8, w: 3.7, h: 3, fov: 30, text: true, blur: 0.3 },
  { u: 0.355, at: [M - 0.72, 0.44, 0.6], az: -30, el: 9, w: 1.45, h: 0.95, fov: 28, text: true, blur: 0.9 },
  { u: 0.385, at: [M - 0.66, 0.44, 0.6], az: -20, el: 7, w: 1.35, h: 0.9, fov: 28, text: true, blur: 0.9 },
  { u: 0.445, at: [M + 0.1, 1.52, -0.1], az: 6, el: 5, w: 3.4, h: 3.12, fov: 30, text: true, blur: 0.3 },
  { u: 0.53, at: [M, 1.2, 0], az: 16, el: 7, w: 3.6, h: 2.6, fov: 30, text: true, blur: 0.4 },
  { u: 0.6, at: [M + 0.08, 0.5, 0.5], az: 12, el: 11, w: 2.55, h: 1.2, fov: 28, text: true, blur: 0.8 },
  { u: 0.69, at: [M + 0.05, 1.5, -0.1], az: -8, el: 5, w: 3.5, h: 3.15, fov: 30, text: true, blur: 0.3 },
  { u: 0.79, at: [K, 1.55, 0], az: -20, el: 9, w: 4.7, h: 3.3, fov: 30, text: true, blur: 0.25, tall: { w: 4.6 } },
  { u: 0.885, at: [K + 0.12, 1.06, 0.5], az: 24, el: 10, w: 4.15, h: 2.2, fov: 28, text: true, blur: 0.55, tall: { at: [K + 0.5, 0.95, 0.6], w: 3.4 } },
  { u: 0.96, at: [K, 1.6, -0.2], az: 7, el: 6, w: 4.4, h: 3.2, fov: 30, text: true, blur: 0.25, tall: { w: 4.5 } },
  { u: 1.12, at: [K, 1.6, -0.2], az: 1, el: 5, w: 4.8, h: 3.3, fov: 30, text: true, blur: 0.25 },
];
export const ORBIT: readonly Shot[] = [-0.5, 0, 1, 1.5].map((u, i) => ({
  u, at: [O, 1.02, 0] as V3, az: [-26, -12, 12, 24][i]!, el: [24, 15, 13, 18][i]!, w: 6.6, h: 2.5, fov: 30, blur: 0.4, text: 'between' as const,
  tall: { w: 4.5, h: 3.2, el: [40, 34, 32, 36][i]! },
}));
export const ZEROS: readonly Shot[] = [
  { u: -0.4, at: [Z + 0.2, 1.42, 0], az: 62, el: 10, w: 4.6, h: 4, fov: 30, text: 'right', blur: 0.2, tall: { text: true } },
  { u: 0.1, at: [Z + 0.2, 1.42, 0], az: 40, el: 6, w: 4.3, h: 3.8, fov: 30, text: 'right', blur: 0.2, tall: { text: true } },
  { u: 0.76, at: [Z + 0.2, 1.44, 0], az: 6, el: 4, w: 4.2, h: 3.7, fov: 32, text: 'right', blur: 0.2, tall: { text: true } },
  { u: 1, at: [Z, 1.6, 0], az: 0, el: 2, w: 2.3, h: 2.6, fov: 42, blur: 0.1 },
  { u: 1.4, at: [Z, 1.6, -1.2], az: 0, el: 0.5, w: 0.5, h: 0.6, fov: 60, blur: 0 },
];
export const FINALE: readonly Shot[] = [
  { u: -0.4, at: [F, 1, 0.2], az: 48, el: 14, w: 4.4, h: 2.8, fov: 28, text: true, blur: 0.4 },
  { u: 0.15, at: [F, 0.94, 0.2], az: 27, el: 7, w: 3.3, h: 2.25, fov: 28, text: true, blur: 0.45 },
  { u: 1, at: [F, 0.94, 0.2], az: -16, el: 6, w: 3.1, h: 2.2, fov: 28, text: true, blur: 0.45 },
  { u: 1.5, at: [F, 1, 0.2], az: -30, el: 9, w: 3.6, h: 2.3, fov: 28, text: true, blur: 0.45 },
];

export const INSTALL: readonly Shot[] = [
  { u: -0.5, at: [W + 0.2, 0.5, 0], az: -52, el: 22, w: 2.4, h: 1.5, fov: 30, text: true, blur: 0.4, tall: { w: 2, az: -46 } },
  { u: 0, at: [W + 0.16, 0.48, 0.08], az: -39, el: 14, w: 1.62, h: 1.26, fov: 30, text: true, blur: 0.45, tall: { at: [W + 0.19, 0.5, 0.08], w: 1.36, h: 1.16, az: -33 } },
  { u: 1, at: [W + 0.14, 0.48, 0.08], az: -22, el: 10, w: 1.5, h: 1.2, fov: 30, text: true, blur: 0.45, tall: { at: [W + 0.17, 0.5, 0.08], w: 1.28, h: 1.14, az: -20 } },
  { u: 1.5, at: [W + 0.14, 0.5, 0], az: -12, el: 13, w: 1.9, h: 1.3, fov: 30, text: true, blur: 0.4, tall: { w: 1.5 } },
];
/** What happens when, in seconds since the section came into place: each command is typed, and what it does. */
export const RUN = { type: [0.3, 2.1, 3.1, 6.6], unpack: 1.2, env: 2.5, load: 3.6, up: [4.6, 5.0, 5.55, 5.8, 6.1], invite: 7.4, end: 8.8 } as const;

interface Seal { body: Mesh; mark: Mesh; ring: Vector4; state: NodeState }

export class Studio implements World {
  readonly scene = new Scene();
  readonly env; readonly movers: Mesh[] = [];
  readonly look: Look;
  readonly parts: Record<string, Part> = {};
  private sets: Record<string, Object3D[]> = { features: [], orbit: [], install: [], zero: [], finale: [] };
  private floor = new Vector4(0, 0.4, 3.4, 1); private spark!: Spark; private path!: Path;
  private module!: BufferGeometry; private sealG!: BufferGeometry; private marks: Record<string, Screen> = {};

  /** Only the light of the room; the things in it are made by build(). */
  constructor(private e: Engine, private t: Copy) {
    const room = [[-11, 0, -9], [11, 7, 9], [0, 1.1, 1.2]] as const;
    this.look = e.day ? { fog: [10.2, 11, 12, 0.0065], glow: [11.4, 11.8, 12.4, 0.42], glowDir: [0, 0.02, -1], room, expo: 2 }
      : { fog: [0.0003, 0.0007, 0.0019, 0.022], glow: [0.0055, 0.019, 0.066, 0.42], glowDir: [0, 0.02, -1], room, expo: 2.6 };
    this.env = e.room([0, 1.1, 1.2], e.day ? [0.9, 1.02, 1.24] : [0.006, 0.009, 0.018], [22, 7, 18], [0, 3.5, 0], [
      [[9, 0.1, 5.4], [0, 6.9, 0.4], [3.1, 3.7, 4.8]],                                          // the big soft light above
      [[0.1, 4.6, 1.1], [-10.9, 2.9, 2.4], [7, 9, 13]], [[0.1, 4.6, 1.1], [10.9, 2.9, 2.4], [8, 9.4, 12]],  // two upright ones at the sides
      [[0.1, 5.4, 0.35], [-10.9, 2.9, -4.6], [3, 7, 20]], [[0.1, 5.4, 0.35], [10.9, 2.9, -4.6], [3, 7, 20]],  // blue rims from behind
      [[16, 0.22, 0.1], [0, 5.2, -8.9], [4, 8, 19]],
      // what the fronts look at: upright strips that slide over the metal when the camera moves, and their light on the floor
      [[1.5, 5.4, 0.1], [-6.4, 2.7, 8.9], [2.6, 3.2, 4.4]], [[0.8, 5.4, 0.1], [-2.3, 2.7, 8.9], [0.9, 1.3, 2.3]], [[1.9, 5.4, 0.1], [4.6, 2.7, 8.9], [2.2, 2.8, 4.1]], [[0.6, 5.4, 0.1], [8.4, 2.7, 8.9], [0.8, 1.4, 3]],
      [[20, 0.04, 3.4], [0, 0.03, 7.2], [0.36, 0.5, 0.84]], [[20, 1.6, 0.1], [0, 0.8, 8.95], [0.3, 0.42, 0.74]],
    ]);
  }

  /** Makes the set in small steps, for the pauses between two pictures: all at once it would hold up the page. */
  *build(): Generator<void> {
    const { e } = this, S = this.scene, sky = new Mesh(new BoxGeometry(260, 60, 120), e.material(FLAT_V, SKY_F, {}, { side: BackSide, depthWrite: false })); sky.renderOrder = 4; sky.position.x = 30; S.add(sky);
    const fm = e.material(FLAT_V, FLOOR_F, { uFloorRough: { value: 0.085 }, uTiles: { value: 0 }, uShine: { value: 0.9 }, uPool: { value: this.floor } });
    const floor = new Mesh(new PlaneGeometry(520, 400).rotateX(-Math.PI / 2), fm); floor.position.x = 30; floor.renderOrder = 2; this.above(floor);
    this.path = new Path(e, [[-14, 1.55], [K + 5, 1.55], [K + 7, 0.6], [96, 0.6]], 1.2, 0.009); this.above(this.path.mesh);
    this.spark = new Spark(e, 0.62); this.above(this.spark.mesh);
    yield; this.module = releaseModule(); yield; this.sealG = seal();
    this.parts.features = yield* this.features(); yield; this.parts.orbit = yield* this.orbit(); yield; this.parts.install = yield* this.install(); yield; this.parts.zero = this.zero(); yield; this.parts.finale = this.finale(); yield;
    // their views are painted once, before anybody comes by
    for (const k in this.parts) { this.parts[k]!.update(0.2, { t: 0, dt: 0, intro: 99, pointer: [0, 0], tall: false }); e.light(); yield; }
  }

  /** Adds what the floor does not mirror. */
  private above(o: Object3D) { o.layers.set(ONLY.picture); this.scene.add(o); }
  private add<T extends Object3D>(set: string, o: T) { this.scene.add(o); this.sets[set]!.push(o); return o; }
  private moves(set: string, afi: Afi) { this.add(set, afi.mesh); this.movers.push(afi.mesh); }
  private show(set: string) { for (const k in this.sets) for (const o of this.sets[k]!) o.visible = k === set; }
  /** What stands around x is lit; everything else rests. */
  private begin(set: string, x: number, pool: number) {
    this.show(set); this.e.around(x); this.e.shared.uLight!.value = 1; this.e.shared.uFog!.value.w = this.look.fog[3]; this.floor.set(x, 0.3, 3.2, pool); this.spark.show([0, 0, 0], 0);
  }

  // ---------------------------------------------------------------- pieces
  private block(set: string, at: V3, ry: number, build: 0 | 1) {
    const { e, t } = this, m = solid(e), body = this.add(set, new Mesh(this.module, m)); body.position.set(...at); body.rotation.y = ry; m.uniforms.uGain!.value = 1.6;
    const s = new Screen(LABEL.w, LABEL.h, 1.5), L = MODULE.label, lit = new Lit(e, s.tex, L.w, L.h, { gain: 1.15 }).place(...local(0, L.y, MODULE.face + 0.004, at, ry), ry); this.add(set, lit.mesh);
    const sock = m.uniforms.uSock!.value as Vector4[];
    labelView(s, t, build);
    // version first, then the build and its digest from the left
    return { at, ry, sock, m, lit, label: (k: number) => lit.veil(0, mix(0.4, 1.02, k), 0.3, 1.1, 0.9, k < 1 ? 1 : 0), socket: (i: number): V3 => local(MODULE.socket.x[i]!, MODULE.socket.y, MODULE.face + 0.012, at, ry) };
  }
  private seal(set: string, state: NodeState): Seal {
    const { e } = this, m = solid(e), body = this.add(set, new Mesh(this.sealG, m)), g = GLOW[state]; m.uniforms.uState!.value.set(g[0], g[1], g[2], state === 'stale' ? 0.6 : 1);
    let s = this.marks[state]; if (!s) { s = this.marks[state] = new Screen(MARK, MARK, 1); markView(s, state); }
    const mark = new Mesh(new PlaneGeometry(0.19, 0.19), new Lit(e, s.tex, 1, 1, { gain: state === 'stale' ? 1.2 : 2.2 }).mesh.material); mark.position.z = SEAL.d / 2 - 0.004; body.add(mark); this.movers.push(body, mark);
    return { body, mark, ring: m.uniforms.uState!.value as Vector4, state };
  }
  private screen(set: string, w: number, h: number, y: number, at: V3, ry: number, ...views: Screen[]) {
    const { e } = this, m = solid(e); m.uniforms.uGain!.value = 1.8;
    const f = this.add(set, new Mesh(panel(w, h, y), m)); f.position.set(...at); f.rotation.y = ry;
    return views.map((s) => { const l = new Lit(e, s.tex, w, h, { gain: 1.55 }).place(...local(0, y, 0.002, at, ry), ry); this.add(set, l.mesh); return l; });
  }
  /** A seal on its way: from `from` in an arc to the front of its socket, then in. */
  private fly(s: Seal, q: number, from: V3, to: V3, ry: number) {
    const a = smooth(seg(q, 0, 0.78)), dock = seg(q, 0.8, 1), away = mix(0.55, 0, 1 - (1 - dock) ** 3), b = s.body;
    const mid: V3 = [mix(from[0], to[0], 0.6), Math.max(from[1], to[1]) + 0.5, mix(from[2], to[2], 0.4) + 0.9], h: V3 = [to[0] + Math.sin(ry) * away, to[1], to[2] + Math.cos(ry) * away];
    const f = (i: 0 | 1 | 2) => (1 - a) ** 2 * from[i] + 2 * a * (1 - a) * mid[i] + a * a * h[i];
    b.position.set(f(0), f(1), f(2)); b.rotation.set((1 - a) * 1.9, ry + (1 - a) * -4.6, (1 - a) * 0.8, 'YXZ'); b.visible = q > 0.001;
    // it touches: a flash and a ring of light run out of the socket
    const hit = seg(q, 0.97, 1.5);
    if (hit > 0 && hit < 1) { const g = GLOW[s.state]; this.spark.show([to[0] + Math.sin(ry) * 0.06, to[1], to[2] + Math.cos(ry) * 0.06], (1 - hit) ** 2 * 0.9, [g[0], g[1], g[2]], 0.12 + hit * 0.85); }
    return smooth(seg(q, 0.94, 1.04));
  }
  private ring(v: Vector4, s: NodeState, k: number, t: number) {
    const g: Glow = GLOW[s], idle = 0.05 + 0.03 * Math.sin(t * 1.9);
    v.set(mix(0.2, g[0], k), mix(0.42, g[1], k), mix(1, g[2], k), mix(idle, g[3], k));
  }

  // ---------------------------------------------------------------- four chapters
  private *features(): Generator<void, Part> {
    const { t } = this, set = 'features';
    const views = [0, 1].map(() => new Screen(RELEASE.w, RELEASE.h)) as [Screen, Screen];
    const ab = [this.block(set, [-1.5, 0, 0.55], 0.12, 0), this.block(set, [1.5, 0, 0.55], -0.12, 1)] as const;
    yield;
    const pan = [this.screen(set, PW, PH, 2.12, [-1.52, 0, -0.75], 0.1, views[0]!)[0]!, this.screen(set, PW, PH, 2.12, [1.52, 0, -0.75], -0.1, views[1]!)[0]!];
    yield;
    const mod = this.block(set, [M, 0, 0.55], 0, 0), rec = new Screen(RECORD.w, RECORD.h), tree = new Screen(TREE.w, TREE.h), [recL, treeL] = this.screen(set, PW, RH, 2.16, [M + 0.1, 0, -0.75], -0.04, rec, tree);
    const seals = NODES.slice(0, 3).map((s) => this.seal(set, s)), from: V3[] = [[M + 5.5, 2.6, 2.6], [M + 5, 1.9, 3.2], [M - 4.6, 2.4, 3]];
    const FLY: readonly (readonly [number, number])[] = [[0.29, 0.372], [0.52, 0.588], [0.548, 0.622]];
    yield;
    // the campaign: a tall view and the four installations on its list
    const camp = new Screen(CAMPAIGN.w, CAMPAIGN.h), [campL] = this.screen(set, CW, CH, 2.02, [K, 0, -0.9], 0, camp), ng = nodeBlock();
    const four = ([[-1.68, 0.5, 0.24], [-0.56, 0.86, 0.08], [0.56, 0.86, -0.08], [1.68, 0.5, -0.24]] as V3[]).map(([x, z, ry], i) => {
      const at: V3 = [K + x, 0, z], m = solid(this.e), b = this.add(set, new Mesh(ng, m)); b.position.set(...at); b.rotation.y = ry;
      const s = new Screen(LABEL.w, LABEL.h, 1), l = NODE.label; labelView(s, t, 0, t.features.campaign.items[i]![0]);
      this.add(set, new Lit(this.e, s.tex, l.w, l.h, { gain: 1 }).place(...local(0, l.y, NODE.face + 0.006, at, ry), ry).mesh);
      return { at, ry, sock: (m.uniforms.uSock!.value as Vector4[])[0]!, to: local(0, NODE.socket.y, NODE.face + 0.008, at, ry), seal: i < 3 ? this.seal(set, 'fixed') : null };
    });
    yield;
    const NEWS = [0.5, 0.588, 0.622, 0.64], MAIL = [0.838, 0.86, 0.882, 0.905];
    const label = (i: number): V3 => { const s = mod.socket(i); return [s[0], 0.105, s[2] + 0.02]; };
    return {
      world: this, shots: FEATURES, caps: CHAPTERS,
      update: (p, c) => {
        this.begin(set, mix(mix(0, M, smooth(seg(p, 0.215, 0.285))), K, smooth(seg(p, 0.71, 0.785))), 1);
        this.e.spin(Math.sin(p * 9) * 0.1);
        // the release's way through the chapters
        const L = 14; this.path.level(0.55); this.path.reach(-1, 999);
        this.path.pulse(0, mix(L - 3, L + M, smooth(seg(p, 0.2, 0.29))), 2.2, p > 0.2 && p < 0.29 ? 1 : 0, 1); this.path.pulse(1, mix(L + M, L + K, smooth(seg(p, 0.7, 0.79))), 2.2, p > 0.7 && p < 0.79 ? 1 : 0, 1);
        this.path.pulse(2, ((c.t * 1.5) % 40), 1.4, 0.45, 0); this.path.pulse(3, 0, 1, 0, 0);
        // 1. two blocks that look the same; the light runs over them and they are not
        const scan = seg(p, 0.1, 0.165), dif = smooth(seg(p, 0.165, 0.19));
        ab.forEach((b, i) => { b.label(smooth(seg(scan * 1.5 - i * 0.35, 0, 0.6))); b.lit.u.uWipe!.value = p > 0.1 && p < 0.18 ? scan * 2.4 - 0.4 - i * 0.6 : -1; b.sock.forEach((s) => this.ring(s, 'unknown', 0, c.t)); });
        ([0, 1] as const).forEach((i) => {
          const l = pan[i]!, k = seg(scan * 1.5 - i * 0.35, 0.1, 1), [a, b, c, d] = RELEASE.digest, [e, f, g, h] = RELEASE.differs;
          releaseView(views[i]!, t, i, dif > 0.5); l.veil(0, mix(a, c, k) / RELEASE.w, b / RELEASE.h, (c + 6) / RELEASE.w, d / RELEASE.h, k < 1 ? 1 : 0); l.veil(1, e / RELEASE.w, f / RELEASE.h, g / RELEASE.w, h / RELEASE.h, 1 - dif);
          pan[i]!.u.uOn!.value = seg(p, 0.055 + i * 0.012, 0.095 + i * 0.012); pan[i]!.u.uWipe!.value = p > 0.1 && p < 0.18 ? scan * 2.4 - 0.4 - i * 0.6 : -1; });
        // 2. the first proof docks and its record is written; 3. every installation counts by itself
        mod.label(1);
        const lit = seals.map((s, i) => { const [a, b] = FLY[i]!; return this.fly(s, (p - a) / (b - a), from[i]!, mod.socket(i), mod.ry); });
        mod.sock.forEach((s, i) => this.ring(s, NODES[i]!, lit[i] ?? 0, c.t));
        const told = mix(RECORD.rows[0], RECORD.rows[1], smooth(seg(p, 0.3, 0.42))); recordView(rec, t); recL!.veil(0, -1, told / RECORD.h, 2, 2, told < RECORD.rows[1] ? 1 : 0);
        const heard = lit[0]! * smooth(seg(p, 0.5, 0.52)) + lit[1]! + lit[2]! + seg(p, 0.62, 0.64); treeView(tree, t, Math.floor(heard + 0.5));
        for (let i = 0; i < 4; i++) { const y = TREE.row[0] + i * TREE.row[1]; treeL!.row(i, (y + 4) / TREE.h, (y + 80) / TREE.h, Math.sin(Math.min(1, Math.max(0, heard - i)) * Math.PI) * 0.4); }
        const swap = seg(p, 0.482, 0.522); recL!.u.uOn!.value = Math.min(seg(p, 0.262, 0.3), 1 - seg(swap, 0, 0.5)); treeL!.u.uOn!.value = seg(swap, 0.5, 1); recL!.mesh.visible = swap < 0.5; treeL!.mesh.visible = swap >= 0.5;
        // 4. three of four have answered; the campaign stays open
        let done = 0;
        four.forEach((n, i) => { const q = (p - 0.785 - i * 0.022) / 0.05, k = n.seal ? this.fly(n.seal, q, [K - 3 + i * 3, 2.9, 4], n.to, n.ry) : 0; done += k; this.ring(n.sock, n.seal ? 'fixed' : 'unknown', k, c.t); });
        {
          const [a, b, c1, d] = CAMPAIGN.bar, n = Math.ceil(done - 0.02), to = (k: number) => (a + ((c1 - a) * k) / four.length) / CAMPAIGN.w, sh = p > 0.93 && p < 0.99 ? 1 - seg(p, 0.945, 0.975) : 0;
          campaignView(camp, t, n); campL!.veil(0, to(done), (b - 1) / CAMPAIGN.h, to(n), (d + 1) / CAMPAIGN.h, done < n ? 0.85 : 0);
          (campL!.u.uShake!.value as Vector3).set(1 - CAMPAIGN.button[1] / CAMPAIGN.h, 1 - CAMPAIGN.button[0] / CAMPAIGN.h, Math.sin(sh * 25) * sh * 0.0125);
        } campL!.u.uOn!.value = seg(p, 0.745, 0.785);
        this.e.shared.uBlob!.value.set(0, -9, 0, 1);
        const cap = CHAPTERS.reduce((a, [f, g]) => Math.max(a, smooth(seg(p, f - 0.02, f + 0.02)) * (1 - smooth(seg(p, g - 0.02, g + 0.02)))), 0.35);
        return { fade: 1 - smooth(seg(p, -0.17, -0.05)) + smooth(seg(p, 1.02, 1.13)), shade: shadeFor(cap * 0.86, c.tall) };
      },
      tags: [
        // on a narrow picture there is room for one label at a time: the newest
        ...NODES.map((_, i): Tag => ({ key: `n${i}`, at: () => label(i), show: (p, c) => p > NEWS[i]! && p < (c.tall && NEWS[i + 1] || 0.735) })),
        ...four.map((n, i): Tag => ({ key: `s${i}`, at: () => [n.at[0], NODE.top + 0.14, n.at[2]], show: (p, c) => p > MAIL[i]! && p < (c.tall && MAIL[i + 1] || 1.05) })),
      ],
    };
  }

  // ---------------------------------------------------------------- where the data come from
  private *orbit(): Generator<void, Part> {
    const { e, t } = this, set = 'orbit', b = this.block(set, [O, 0, 0], 0, 0), afi = new Afi(e, [O, MODULE.top + 0.02, 0], 0.62, 0); this.moves(set, afi); yield;
    const g = plaque(), all = t.scope.mvpItems.map((name, i) => {
      const m = solid(e), body = this.add(set, new Mesh(g, m)), s = new Screen(FACE.w, FACE.h, 1); plaqueView(s, i, name);
      const face = new Lit(e, s.tex, PLAQUE.w - 0.07, (PLAQUE.w - 0.07) * (FACE.h / FACE.w), { gain: 1.25 }); face.mesh.position.set(0, 0, PLAQUE.d / 2 + 0.0015); body.add(face.mesh); this.movers.push(body, face.mesh);
      return { body, st: m.uniforms.uState!.value as Vector4, face, k: 0, at: new Vector3() };
    });
    yield;
    const ring = new Path(e, Array.from({ length: 65 }, (_, i) => { const a = (i / 64) * Math.PI * 2; return [O + Math.sin(a) * 2.95, Math.cos(a) * 1.95] as const; }), 0, 0.007); this.add(set, ring.mesh).layers.set(ONLY.picture);
    const feed = [0, 1, 2].map(() => { const s = new Spark(e, 0.3); this.above(s.mesh); return s; });
    let turn = 0.5, speed = 1;
    const place = (i: number, tall: boolean): V3 => {
      const a = turn + (i / all.length) * Math.PI * 2, rx = tall ? 1.62 : 2.95, rz = tall ? 2.15 : 1.95;
      return [O + Math.sin(a) * rx, 0.98 + Math.sin(a * 2 + i) * 0.06, Math.cos(a) * rz];
    };
    return {
      world: this, shots: ORBIT, sway: 0.7,
      update: (p, c) => {
        this.begin(set, O, 1.3); this.path.level(0.35); for (let i = 0; i < 4; i++) this.path.pulse(i, 0, 1, 0, 0);
        const sel = orbit.sel; speed += ((sel === null ? 1 : 0) - speed) * Math.min(1, c.dt * 5); turn += c.dt * speed * 0.13; e.spin(Math.sin(c.t * 0.12) * 0.25);
        b.label(1); b.sock.forEach((s, i) => this.ring(s, 'fixed', 0.5 + 0.5 * Math.sin(c.t * 1.3 - i * 0.9), c.t));
        all.forEach((q, i) => {
          q.k += ((sel === i ? 1 : 0) - q.k) * Math.min(1, c.dt * 7);
          const h = place(i, c.tall), a = turn + (i / all.length) * Math.PI * 2, k = smooth(q.k), y = h[1] + k * 0.12;
          q.at.set(mix(h[0], O + (h[0] - O) * 0.72, k), y, mix(h[2], 2.35, k)); q.body.position.copy(q.at);
          q.body.rotation.set(-0.06 * (1 - k), Math.sin(a) * 0.62 * (1 - k), 0); q.body.scale.setScalar(1 + k * 0.22);
          const back = (1 - Math.cos(a)) / 2, dim = sel === null ? 1 : mix(0.4, 1, k); q.st.set(0.2, 0.47, 1, mix(0.35, 1, k)); q.face.u.uGain!.value = mix(1.25, 0.62, back * (1 - k)) * dim + k * 0.35;
        });
        ring.level(c.tall ? 0 : 0.42); ring.mesh.visible = !c.tall; for (let i = 0; i < 4; i++) ring.pulse(i, (((turn / (Math.PI * 2) + i / 4) % 1) * ring.length), 1.5, i < 2 ? 0.55 : 0, 0);
        // what the chosen (or the front) source sends goes into the release
        const src = sel === null ? null : all[sel]!;
        feed.forEach((s, i) => { const q = (c.t * 0.75 + i / 3) % 1, h = src ? src.at : null; s.show(h ? [mix(h.x, O, q), mix(h.y + 0.1, MODULE.top, q) + Math.sin(q * Math.PI) * 0.35, mix(h.z - 0.1, 0.1, q)] : [0, 0, 0], h ? Math.sin(q * Math.PI) * 0.7 : 0); });
        const front = all.reduce((x, q) => (q.at.z > x.at.z ? q : x), all[0]!), look = sel === null ? front : all[sel]!;
        afi.update(c.t, c.dt, sel === null ? 'idle' : 'happy', [look.at.x, look.at.y, look.at.z + 1.2], 1); e.shared.uBlob!.value.set(O, MODULE.top, 0, 0.46);
        return { fade: 1 - smooth(seg(p, -0.42, -0.1)) + smooth(seg(p, 1.1, 1.4)), shade: [0, 0, 0.5, 0.6] };
      },
      tags: all.map((q, i): Tag => ({ key: `orb${i}`, at: () => [q.at.x, q.at.y, q.at.z], show: () => true, free: true })),
    };
  }

  // ---------------------------------------------------------------- a server of one's own
  private *install(): Generator<void, Part> {
    const { e } = this, set = 'install', m = solid(e), box = this.add(set, new Mesh(cabinet(), m)), post = m.uniforms.uState!.value as Vector4, front = CABINET.d / 2 - 0.022; box.position.x = W;
    yield;
    const units: { body: Mesh; m: typeof m; state: Vector4 }[] = [];
    for (const s of SERVICES) { const u = solid(e), body = this.add(set, new Mesh(service(s), u)); this.movers.push(body); units.push({ body, m: u, state: u.uniforms.uState!.value as Vector4 }); yield; }
    const afi = new Afi(e, [W + 0.02, CABINET.h + 0.008, -0.02], 0.34, -0.25); this.moves(set, afi);
    let told = 0, last = 0, said = -1;
    const say = (n: number) => { if (n !== said && setup.tell) { said = n; setup.tell(n); } }, all = (p: number) => { told = p; };
    const part: Part & { all: typeof all } = {
      world: this, shots: INSTALL, busy: false, all,
      update: (p, c) => {
        const gone = Math.min(0.1, Math.max(0, c.t - last)); last = c.t;
        if (p < -0.45) told = 0; else if (told || p > -0.05) told += gone;
        const s = told; part.busy = s > 0 && s < RUN.end; say(s < RUN.end ? RUN.type.filter((x) => s >= x).length : RUN.type.length + 1);
        const up = RUN.up.filter((x) => s >= x).length, on = RUN.up.reduce((a, x) => a + smooth(seg(s, x, x + 0.3)), 0) / RUN.up.length, set0 = smooth(seg(s, RUN.env, RUN.env + 0.5));
        this.begin(set, W, 0.35 + 1.15 * on); e.spin(mix(0.5, -0.35, seg(p, -0.3, 1.1)) + Math.sin(c.t * 0.13) * 0.06);
        post.set(0.2, 0.47, 1, 0.2 * set0 + (on > 0 ? 0.2 + 0.31 * on : 0)); (m.uniforms.uPath!.value as Vector4).w = 0.25 + 0.75 * on;
        units.forEach((q, i) => {
          const fly = seg(s, RUN.unpack + i * 0.09, RUN.unpack + i * 0.09 + 1.05), a = 1 - (1 - fly) ** 3, into = smooth(seg(s, RUN.load + i * 0.14, RUN.load + i * 0.14 + 0.62)), y = PLACES[i]!.y - PLACES[i]!.half;
          // from behind the camera onto its rails, half way in; then home
          q.body.visible = fly > 0;
          const away = (1 - a) * (1 - seg(fly, 0.55, 0.95)); q.body.position.set(W + 2.4 * away, y + (0.9 + i * 0.2) * away, front + mix(mix(4.6, 0.4 + (4 - i) * 0.055, a), 0, into));
          q.body.rotation.set(0, -0.9 * away, 0);
          const t = s - RUN.up[i]!, k = t <= 0 ? 0 : t < 0.07 ? 0.9 : t < 0.13 ? 0.15 : t < 0.2 ? 1.2 : 1 + 0.25 * Math.exp((0.2 - t) * 5);
          // the second one only prepares the database, then it is done
          const level = i === 1 ? k * mix(1, 0.1, smooth(seg(t, 0.4, 0.9))) : k;
          q.state.set(0.2, 0.47, 1, level); q.m.uniforms.uRun!.value = i === 1 ? level : Math.min(1, k); (q.m.uniforms.uPath!.value as Vector4).w = 0.25 + 0.9 * on;
        });
        const n = Math.max(0, up - 1), t = up ? s - RUN.up[n]! : 9;
        if (t < 0.5) this.spark.show([W + 0.2, PLACES[n]!.y, front + 0.1], (1 - t / 0.5) ** 2 * 0.5, [0.2, 0.47, 1]);
        // the web service answers: whoever opens the address comes along the light in the floor
        this.path.level(0.16 + 0.5 * on); this.path.reach(-1, 999);
        for (let i = 0; i < 4; i++) this.path.pulse(i, 14.2 + mix(W - 7, W + 0.05, (c.t * 0.22 + i / 4) % 1), 1.1, smooth(seg(s, RUN.up[4], RUN.up[4] + 0.6)) * 0.8, i % 2);
        const mood = s < RUN.up[0] ? 'sleep' : s > RUN.invite ? 'happy' : 'idle', look = up ? PLACES[n]!.y : 0.3;
        afi.update(c.t, c.dt, mood, s > RUN.invite ? [W - 0.6 + c.pointer[0] * 3, 1.0 + c.pointer[1], 4] : s < RUN.up[0] ? null : [W + 0.2, look, 2], mood === 'sleep' ? 0.55 : 1, Math.max(0, Math.sin(seg(s, RUN.invite, RUN.invite + 0.45) * Math.PI)) * 0.3);
        e.shared.uBlob!.value.set(W + 0.02, CABINET.h, -0.02, 0.27);
        return { fade: 1 - smooth(seg(p, -0.42, -0.12)) + smooth(seg(p, 1.08, 1.4)), shade: shadeFor(0.86, c.tall) };
      },
      tags: SERVICES.map((_, i): Tag => ({ key: `i${i}`, at: () => [W + CABINET.w / 2 + 0.012, PLACES[i]!.y, CABINET.d / 2], show: (p) => told > RUN.load + i * 0.14 + 0.45 && p < 1.25, state: () => ({ state: told >= RUN.up[i]! ? 'fixed' : 'unknown', version: '' }) })),
    };
    return part;
  }

  // ---------------------------------------------------------------- what it costs
  private zero(): Part {
    const { e } = this, set = 'zero', m = solid(e), z = this.add(set, new Mesh(zero(), m)); z.position.set(Z, 0.02, 0); this.movers.push(z);
    const afi = new Afi(e, [Z + 1.6, 0.012, 0.6], 0.56, -0.1); this.moves(set, afi);
    const halo = new Spark(e, 3.4); this.above(halo.mesh);
    return {
      world: this, shots: ZEROS,
      update: (p, c) => {
        this.begin(set, Z, 1.6); this.path.level(0.3); for (let i = 0; i < 4; i++) this.path.pulse(i, 14 + mix(Z - 9, Z + 9, (c.t * 0.12 + i / 4) % 1), 1.6, i < 2 ? 0.5 : 0, 0);
        // the lights go around it: a line of light runs over the metal
        e.spin(mix(1.5, -1.1, seg(p, -0.3, 0.95)) + Math.sin(c.t * 0.15) * 0.06); z.rotation.y = mix(-0.32, 0, smooth(seg(p, 0, 0.9)));
        afi.update(c.t, c.dt, p > 0.72 ? 'happy' : 'idle', p < 0.6 ? [Z - 0.6, 2.7, 1.2] : [Z + 0.6, 1.4, 5], 1, Math.max(0, Math.sin(seg(p, 0.72, 0.78) * Math.PI)) * 0.3); e.shared.uBlob!.value.set(Z + 1.6, 0, 0.6, 0.46);
        m.uniforms.uState!.value.set(0.14, 0.36, 1, 1); m.uniforms.uTop!.value = (c.t * 0.11 + p * 0.9) % 1;
        halo.show([Z, 1.62, -2.6], 0.13, [0.12, 0.32, 1]);
        return { fade: 1 - smooth(seg(p, -0.34, -0.08)) + smooth(seg(p, 1.02, 1.3)), shade: shadeFor(0.7 * (1 - smooth(seg(p, 0.86, 1))), c.tall, 'right') };
      },
      tags: [],
    };
  }

  // ---------------------------------------------------------------- the last calm picture
  private finale(): Part {
    const { e } = this, set = 'finale', b = this.block(set, [F, 0, 0.2], 0, 0), seals = [0, 1, 2].map(() => this.seal(set, 'fixed')), states: NodeState[] = ['fixed', 'fixed', 'fixed', 'unknown'];
    const afi = new Afi(e, [F + 0.72, MODULE.top + 0.02, 0.2], 0.62, 0); this.moves(set, afi);
    return {
      world: this, shots: FINALE,
      update: (p, c) => {
        this.begin(set, F, 1.5); this.path.level(0.5); for (let i = 0; i < 4; i++) this.path.pulse(i, 14 + mix(F - 10, F + 10, (c.t * 0.1 + i / 4) % 1), 1.8, i < 2 ? 0.7 : 0, i ? 0 : 1);
        e.spin(Math.sin(p * 3) * 0.2 + Math.sin(c.t * 0.13) * 0.08); b.label(1);
        const lit = seals.map((s, i) => this.fly(s, (p + 0.3 - i * 0.12) / 0.3, [F + 4.5, 2.6, 3.4], b.socket(i), b.ry)); b.sock.forEach((s, i) => this.ring(s, states[i]!, i < 3 ? lit[i]! : 0, c.t));
        afi.update(c.t, c.dt, c.t % 11 < 1.6 ? 'happy' : 'idle', [F + 1 + c.pointer[0] * 5, 1.6 + c.pointer[1] * 2.6, 6], 1); e.shared.uBlob!.value.set(F + 0.72, MODULE.top, 0.2, 0.46);
        return { fade: 1 - smooth(seg(p, -0.34, -0.08)) + smooth(seg(p, 1.12, 1.42)), shade: shadeFor(0.84, c.tall) };
      },
      tags: states.map((_, i): Tag => ({ key: `f${i}`, at: () => { const s = b.socket(i); return [s[0], 0.105, s[2] + 0.02]; }, show: (p, c) => p > 0.1 && p < 1.2 && (!c.tall || Math.floor(c.t / 2.6) % 4 === i) })),
    };
  }
}
