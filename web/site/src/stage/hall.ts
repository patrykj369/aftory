// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The hall: a customer's row of racks in front, a workstation beside it and the
// rows of a data centre behind (the cloud), with Aftory's own view on a big
// screen. The hero, the story of forty days, its result and the view over all
// installations take place here, so the camera can go from one to the other
// without a cut. Every state shown comes from src/demo/story.ts.
import { BackSide, BoxGeometry, InstancedBufferAttribute, InstancedMesh, Matrix4, Mesh, PlaneGeometry, Scene, Vector3, Vector4, type Object3D, type PerspectiveCamera } from 'three';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { beats } from '../demo/story';
import { Afi, type Mood } from './afi';
import { Engine, ONLY, type Look, type World } from './engine';
import { BEAM_F, FLAT_V, FLOOR_F, LAMP_F, SKY_F } from './glsl';
import { GLOW, Lit, Path, Racks, Spark, blend, row, solid, type Glow } from './kit';
import { BIG, DESK, RACK, TRAY, bigScreen, desk, rack, tray } from './models';
import { CONSOLE, Screen, consoleView, deskView } from './screens';
import { mix, seg, smooth, type Shot, type V3 } from './shots';
import { shadeFor, verdict, type Clock, type Part, type Tag } from './part';

const W = 0.605;                          // one rack and its gap
const AISLE = -9.4;                       // the middle of the aisle the camera flies through
const line = (n: number, x0: number, z: number, ry = 0, gap?: (x: number) => boolean) => Array.from({ length: n }, (_, i) => [x0 + i * W, z, ry] as const).filter(([x]) => !gap?.(x));
const FRONT = line(14, 0, 0);
const gate = (x: number) => x > -2.3 && x < -0.7;
const CLOUD = [...line(33, -10.6, AISLE + 1.5, Math.PI, gate), ...line(33, -10.6, AISLE - 1.5)];
const BLOCK = [...line(28, -0.3, -2.6), ...line(28, -0.3, -5.2)];
const REST = [0, 1, 2, 3, 4].flatMap((k) => line(62, -19, AISLE - 4.2 - k * 2.6, 0, (x) => Math.abs(((x + 19) % 8.5) - 8) < 0.5));
const RACKS = [...FRONT, ...CLOUD, ...BLOCK, ...REST];
const WS = { x: -2.75, z: 1.55, ry: 0.3 };
const SCREEN = { x: -4.15, z: -3.4, ry: 0.06 };
const DARK = 3;                           // the rack that has sent nothing

// ---------------------------------------------------------------- the story, by progress of its section
export const DAYS: readonly (readonly [number, number])[] = [[0.175, 0.313], [0.335, 0.478], [0.5, 0.663], [0.685, 0.788], [0.81, 0.925]];
/** when each installation's state changes with each beat: cloud, server, workstation */
const TURN: readonly (readonly [number, number, number])[] = [[0, 0, 0], [0.352, 0.362, 0.372], [0.58, 0.62, 0.65], [2, 0.735, 2], [2, 2, 0.855]];
export function installation(p: number, i: number): { state: NodeState; version: string; flash: number } {
  let k = 0;
  TURN.forEach((x, j) => { if (p >= x[i]! && (j === 0 || beats[j]!.nodes[i] !== beats[k]!.nodes[i])) k = j; });
  return { state: beats[k]!.nodes[i]!, version: beats[k]!.versions[i]!, flash: k ? 1 - seg(p, TURN[k]![i]!, TURN[k]![i]! + 0.03) : 0 };
}
/** the day on the counter: it runs between the events and stands still while one is told */
export const dayNumber = (p: number) => DAYS.reduce((n, [a], i) => { const from = i ? beats[i - 1]!.day : 0; return p < a - 0.022 ? n : Math.round(mix(from, beats[i]!.day, seg(p, a - 0.022, a + 0.008))); }, 0);

const C: V3 = [SCREEN.x, BIG.y, SCREEN.z];
const NEAR = (SCREEN.ry * 180) / Math.PI;
export const STORY: readonly Shot[] = [
  { u: -0.12, at: [2.15, 1.42, 0], az: 41, el: 4, w: 4.7, h: 2.9, fov: 34, text: true, blur: 0.3, focus: -0.6, tall: { at: [1.35, 1.25, 0], w: 3.9, h: 3.1, az: 36, text: 'top' } },
  { u: 0, at: [2.15, 1.42, 0], az: 39, el: 4, w: 4.7, h: 2.9, fov: 34, text: true, blur: 0.3, focus: -0.6, tall: { at: [1.35, 1.25, 0], w: 3.9, h: 3.1, az: 35, text: 'top' } },
  { u: 0.1, at: [0.3, 1.25, -1.2], az: 29, el: 9, w: 7.6, h: 4.2, fov: 40, text: true, blur: 0.12, tall: { at: [-0.5, 1.3, -1.2], w: 5.6 } },
  { u: 0.18, at: [-1.2, 1.2, -1.6], az: 15, el: 11.5, w: 9.4, h: 4.4, fov: 42, text: true, blur: 0.05, tall: { at: [-2.1, 1.2, -1.6], w: 6.6, az: 11 } },
  { u: 0.275, at: [-1.4, 1.2, -1.6], az: 7, el: 9.5, w: 8.9, h: 4.2, fov: 42, text: true, blur: 0.05, tall: { at: [-2.3, 1.2, -1.6], w: 6.6, az: 5 } },
  { u: 0.336, at: C, az: NEAR - 14, el: 1.5, w: 5.2, h: 3, fov: 30, text: true, blur: 0.5 },
  { u: 0.385, at: C, az: NEAR - 5, el: 1, w: 4.9, h: 2.9, fov: 30, text: true, blur: 0.5 },
  { u: 0.42, at: [5.4, 0.62, 0.8], az: 58, el: 9, w: 3.4, h: 2, fov: 38, text: true, blur: 0.7, tall: { w: 1.9 } },
  { u: 0.49, at: [0.9, 0.74, 0.8], az: 68, el: 6, w: 3, h: 1.9, fov: 40, text: true, blur: 0.7, tall: { w: 1.8 } },
  { u: 0.53, at: [5.4, 1.75, -4.4], az: 78, el: 18, w: 4.6, h: 3, fov: 44, text: true, blur: 0.2, tall: { w: 2.8 } },
  { u: 0.562, at: [5.6, 1.2, AISLE], az: 89, el: 5, w: 2.7, h: 2, fov: 52, text: true, blur: 0.35, tall: { w: 1.9 } },
  { u: 0.625, at: [-2.4, 1.15, AISLE], az: 90, el: 2, w: 2.7, h: 2, fov: 52, text: true, blur: 0.35, tall: { w: 1.9 } },
  { u: 0.645, at: [-1.9, 1.5, AISLE + 0.7], az: 86, el: 27, w: 3.2, h: 2.2, fov: 48, text: true, blur: 0.2, tall: { w: 2.2 } },
  { u: 0.668, at: [-0.6, 1.6, -4.4], az: 66, el: 17, w: 4.6, h: 3, fov: 42, text: true, blur: 0.2, tall: { w: 2.8 } },
  { u: 0.705, at: [1.55, 1.55, 0.2], az: 34, el: 7, w: 4.2, h: 2.4, fov: 30, text: true, blur: 0.5, tall: { at: [0.95, 1.5, 0.2], w: 2.7 } },
  { u: 0.785, at: [1.2, 1.62, 0.2], az: 24, el: 5, w: 3.7, h: 2.2, fov: 30, text: true, blur: 0.5, tall: { at: [0.7, 1.6, 0.2], w: 2.4 } },
  { u: 0.835, at: [WS.x, 0.98, WS.z], az: 44, el: 10, w: 2.7, h: 1.75, fov: 30, text: true, blur: 0.6, tall: { w: 2.3 } },
  { u: 0.915, at: [WS.x, 1, WS.z], az: 30, el: 6, w: 2.5, h: 1.6, fov: 30, text: true, blur: 0.6, tall: { w: 2.2 } },
];
/** What the forty days come to. The camera leaves the workstation and goes back until all three are in the picture. */
export const VERDICT: readonly Shot[] = [
  { u: -0.62, at: [0.1, 1.3, -1.2], az: 32, el: 9, w: 9.6, h: 4.2, fov: 38, text: 'over', blur: 0.12, tall: { at: [-0.9, 1.2, -1], w: 5.8, h: 5, el: 14 } },
  { u: 0, at: [0.95, 1.2, -2.2], az: 24, el: 13, w: 13.4, h: 4.7, fov: 40, text: 'over', blur: 0.06, tall: { at: [-0.75, 0.6, -1.7], w: 6.7, h: 6.4, el: 31 } },
  { u: 1, at: [0.95, 1.2, -2.6], az: 21, el: 15.5, w: 14.2, h: 4.95, fov: 40, text: 'over', blur: 0.06, tall: { at: [-0.75, 0.6, -2.1], w: 7.1, h: 6.8, el: 35 } },
  { u: 1.9, at: [0.95, 1.2, -3], az: 17, el: 20, w: 15.6, h: 5.7, fov: 40, text: 'over', blur: 0.06, tall: { at: [-0.75, 0.6, -2.6], w: 7.8, h: 7.2, el: 40 } },
];
/** seconds after which the customer's server and the workstation lose their confirmation */
export const LOST = [1.5, 2.9] as const;
/** a lamp that goes out: it falters, flares up once more and fades; `q`: seconds since it began */
const falter = (q: number) => (q <= 0 ? 1 : q < 0.05 ? 0.25 : q < 0.11 ? 1.15 : q < 0.17 ? 0.1 : q < 0.23 ? 0.8 : 0.45 * Math.exp((0.23 - q) * 9));
export const FLEET: readonly Shot[] = [
  { u: -0.35, at: [0.3, 0, -2.6], az: 40, el: 15, w: 11, h: 6, fov: 36, text: true, blur: 0.12, tall: { at: [-1.1, 0.4, -2], w: 6.8, h: 5.4, fov: 44, el: 22 } },
  { u: 0.15, at: [0.1, 0, -3.8], az: 27, el: 23, w: 12.8, h: 7, fov: 36, text: true, blur: 0.12, tall: { at: [-1.5, 0.4, -1.8], w: 7.6, h: 6.2, fov: 44, el: 30 } },
  { u: 1, at: [0.2, 0, -5.4], az: -14, el: 33, w: 15.4, h: 8.6, fov: 36, text: true, blur: 0.12, tall: { at: [-1.5, 0.4, -2.8], w: 8.6, h: 7.4, fov: 44, el: 39 } },
  { u: 1.35, at: [0.2, 0, -5.8], az: -24, el: 37, w: 16.5, h: 9.5, fov: 36, text: true, blur: 0.12, tall: { at: [-1.5, 0.4, -3.4], w: 9.6, h: 8, fov: 44, el: 44 } },
];

/** seconds the lights take to come on when the page opens */
export const INTRO = 4.2;
const seen: V3 = [0, 2.1, 6];

export class Hall implements World {
  readonly scene = new Scene();
  readonly env; readonly movers: Mesh[];
  readonly look: Look;
  private rows: Racks;
  private lamps: InstancedBufferAttribute; private lampMesh: InstancedMesh; private lampGain; private beamGain; private solid; private deskMat; private bigMat;
  private path: Path; private branch: Path; private home: Path; private sparks: Spark[];
  private afi: Afi; private console = new Screen(CONSOLE.w, CONSOLE.h); private monitor = new Screen(512, 300, 1);
  private consoleLit: Lit; private deskLit: Lit; private desk: Mesh; private big: Mesh;
  private v = new Vector3();
  private fogBase: number;
  /** seconds into the result, and what the page was told of it last */
  private told = 0; private last = 0; private said = 0;

  constructor(private e: Engine, private t: Copy) {
    const room = [[-26, 0, -26], [26, 4.6, 16], [2, 1.5, 3]] as const;
    this.look = e.day ? { fog: [10.5, 11.2, 12.2, 0.0095], glow: [11.6, 12, 12.6, 0.5], glowDir: [-0.78, 0.02, -0.62], room, expo: 2 }
      : { fog: [0.0004, 0.0009, 0.0024, 0.03], glow: [0.0075, 0.026, 0.088, 0.5], glowDir: [-0.78, 0.02, -0.62], room, expo: 2.2 };
    this.env = e.room([2, 1.5, 3], e.day ? [0.95, 1.08, 1.3] : [0.005, 0.008, 0.016], [52, 4.7, 42], [0, 2.3, -5], [
      ...Array.from({ length: 9 }, (_, k) => [[46, 0.05, 0.16], [0, 4.55, 6.4 - k * 2.6], [9, 10.6, 13]] as [V3, V3, V3]),
      [[0.2, 3.4, 30], [-25.6, 2.2, -8], [0.2, 0.55, 1.5]], [[30, 3.6, 0.2], [-10, 2.4, -25.6], [0.14, 0.4, 1.1]],   // the glow at the far end
      [[50, 2.4, 0.2], [0, 3.2, 15.6], [0.5, 0.62, 0.86]], [[8, 3.2, 0.2], [13, 2.6, 15.4], [2.6, 3.0, 3.6]], [[0.2, 3.0, 12], [25.6, 2.6, 6], [1.6, 1.9, 2.5]],
    ]);
    this.fogBase = this.look.fog[3];
    const S = this.scene, add = <T extends Object3D>(o: T, mirror = true) => { S.add(o); if (!mirror) o.layers.set(ONLY.picture); return o; };
    this.solid = solid(e, true); this.solid.uniforms.uPath!.value.w = 1;
    this.rows = new Racks(([0, 1, 2, 3, 4] as const).map((l) => (l < 2 ? [rack(0, l)] : [0, 1, 2].map((k) => rack(k, l)))), this.solid, RACKS, RACKS.length - REST.length);
    S.add(...this.rows.meshes);

    const trays = [[0.9, 0, 5], [0.7, -2.6, 7], [0.7, -5.2, 7], [-9.4, AISLE + 1.5, 9], [-9.4, AISLE - 1.5, 9], [-13, AISLE - 4.2, 11], [-13, AISLE - 6.8, 11]].flatMap(([x, z, n]) => Array.from({ length: n! }, (_, i) => [x! + i * TRAY, z!, 0] as const));
    add(row(tray(), this.solid, trays, 2.86), false);

    // lamps, and the light hanging under them
    const n = 9, lg = new BoxGeometry(46, 0.03, 0.09), bg = new PlaneGeometry(46, 2.1), M = new Matrix4();
    this.lamps = new InstancedBufferAttribute(new Float32Array(n).fill(1), 1); lg.setAttribute('iOn', this.lamps); bg.setAttribute('iOn', this.lamps);
    const lm = e.material(FLAT_V, LAMP_F, { uGain: this.lampGain = { value: 3 } }), bm = e.material(FLAT_V, BEAM_F, { uGain: this.beamGain = { value: 0.03 } }, { ...Engine.glowing, side: 2 });
    const lamps = new InstancedMesh(lg, lm, n), beams = new InstancedMesh(bg, bm, n); beams.renderOrder = 6;
    for (let k = 0; k < n; k++) { const z = 6.4 - k * 2.6; lamps.setMatrixAt(k, M.makeTranslation(0, 4.55, z)); beams.setMatrixAt(k, M.makeTranslation(0, 4.55 - 1.05, z)); }
    this.lampMesh = add(lamps); add(beams, false);

    const sky = new Mesh(new BoxGeometry(120, 60, 120), e.material(FLAT_V, SKY_F, {}, { side: BackSide, depthWrite: false })); sky.renderOrder = 4; add(sky);   // last of the solid things: only where nothing else is
    const floor = new Mesh(new PlaneGeometry(480, 480).rotateX(-Math.PI / 2), e.material(FLAT_V, FLOOR_F, { uFloorRough: { value: 0.14 }, uTiles: { value: 1 }, uShine: { value: 1 }, uPool: { value: new Vector4(0, 0, 1, 0) } })); floor.renderOrder = 2; add(floor, false);   // after everything that stands on it

    // the way of a release: along the customer's row, past the workstation, into the cloud's aisle
    this.path = new Path(e, [[13, 5.4], [8.8, 1.32], [-1.5, 1.32], [-1.5, AISLE], [10.4, AISLE]]);
    this.branch = new Path(e, [[0.4, 1.32], [-1.5, 1.86], [-2.7, 1.86]], 0.4);
    this.home = new Path(e, [[-1.5, -1.2], [-1.5, -2.05], [SCREEN.x + 0.8, -2.05]], 0.5);
    for (const p of [this.path, this.branch, this.home]) add(p.mesh, false);
    this.sparks = [0, 1, 2].map(() => new Spark(e, 0.5)); this.sparks.forEach((s) => add(s.mesh, false));

    this.deskMat = solid(e); this.deskMat.uniforms.uPath!.value.w = 0.4;
    const d = this.desk = add(new Mesh(desk(), this.deskMat)); d.position.set(WS.x, 0, WS.z); d.rotation.y = WS.ry;
    const at = (x: number, y: number, z: number, o: { x: number; z: number; ry: number }): V3 => [o.x + x * Math.cos(o.ry) + z * Math.sin(o.ry), y, o.z - x * Math.sin(o.ry) + z * Math.cos(o.ry)];
    const s = DESK.screen;
    this.deskLit = new Lit(e, this.monitor.tex, s.w, s.h).place(...at(s.x, s.y, s.z + 0.004, WS), WS.ry); add(this.deskLit.mesh);
    this.bigMat = solid(e); this.bigMat.uniforms.uGain!.value = 2.4;
    const b = this.big = add(new Mesh(bigScreen(), this.bigMat)); b.position.set(SCREEN.x, 0, SCREEN.z); b.rotation.y = SCREEN.ry;
    this.consoleLit = new Lit(e, this.console.tex, BIG.w, BIG.h, { gain: 1.7 }).place(...at(0, BIG.y, 0.002, SCREEN), SCREEN.ry); add(this.consoleLit.mesh);

    this.afi = new Afi(e, [0.02, RACK.h + 0.008, 0.1], 0.56, 0.5); add(this.afi.mesh);
    this.movers = [this.afi.mesh, this.big, this.consoleLit.mesh];
  }

  /** Light of the racks and the way it reaches them, for the opening and for progress p of the story. */
  private racks(p: number, c: Clock) {
    const on = c.intro / INTRO, breathe = 0.5 + 0.5 * Math.sin(c.t * 1.7), alarm = 0.72 + 0.28 * Math.sign(Math.sin(c.t * 5.2));
    const out = smooth(seg(p, 0.02, 0.1));   // the opening's lights go out: the story starts from nothing known
    const wave = (i: number, x: number, o: number[]) => {
      let a: Glow = GLOW.unknown, b: Glow = a, k = 1;
      const step = (from: number, len: number, to: Glow) => { const q = smooth(seg(p, from, from + len)); if (q > 0) { a = k >= 1 ? b : [...blend(a, b, k, [])] as unknown as Glow; b = to; k = q; } };
      if (i === 0) {
        step(0.352 + Math.max(0, x + 11) * 0.0008, 0.016, GLOW.pending);
        // the light runs through the aisle just ahead of the camera
        step(mix(0.546, 0.622, seg(-x, -8.8, 7)), 0.01, GLOW.fixed);
      } else {
        step(0.43 + seg(-x, -7.4, 0) * 0.052, 0.012, GLOW.pending);
        step(0.6 + seg(-x, -7.4, 0) * 0.03, 0.012, GLOW.fixed);
        step(0.728 + seg(x, 0, 4.5) * 0.022, 0.008, GLOW.affected);
      }
      blend(a, b, k, o);
      if (b === GLOW.pending || a === GLOW.pending) o[3]! *= mix(1, 0.75 + 0.5 * breathe, b === GLOW.pending ? k : 1 - k);
      if (b === GLOW.affected) o[3]! *= mix(1, alarm, k * (1 - seg(p, 0.76, 0.78)));
    };
    const o2 = [0, 0, 0, 0];
    const story = p > 0.001;
    this.rows.each(0, FRONT.length, (x, _z, n, o) => {
      const lit = n === DARK ? 0 : smooth(seg(on, 0.42 + (13 - n) * 0.03, 0.5 + (13 - n) * 0.03));
      blend(GLOW.off, GLOW.fixed, lit * (0.93 + 0.07 * breathe), o);
      if (story) { wave(1, x, o2); for (let k = 0; k < 4; k++) o[k] = mix(o[k]!, o2[k]!, out); }
    });
    const far = smooth(seg(on, 0.1, 0.55));
    // in the aisle the lights right beside the camera would shine through the text on the left
    const aisle = c.tall ? 0 : smooth(seg(p, 0.53, 0.56)) * (1 - smooth(seg(p, 0.65, 0.675))), eye = this.e.cam.position.x;
    const cloud = (x: number, z: number, _i: number, o: number[]) => {
      const h = Math.abs(Math.sin(x * 91.3 + z * 17.7) * 43758.5) % 1;
      blend(GLOW.off, GLOW.fixed, far * (h > 0.86 ? 0.06 : 0.8), o);
      if (story) { wave(0, x, o2); for (let k = 0; k < 4; k++) o[k] = mix(o[k]!, o2[k]!, out); }
      if (aisle && z > AISLE && z < AISLE + 2) o[3]! *= mix(1, 0.06 + 0.94 * smooth(seg(eye - x, 2.4, 5.6)), aisle);
    };
    this.rows.each(FRONT.length, RACKS.length, cloud);
  }
  arrange(picture: PerspectiveCamera, pix: number, fine: number, mirror: PerspectiveCamera, mirrorPix: number, tier: number) {
    const eye = picture.position;
    // between the two rows of the aisle nothing else can be seen, except through its gate
    const behind = Math.abs(eye.z - AISLE) < 1.3 && eye.y < 1.9 && Math.abs(eye.x) < 9 ? (_x: number, z: number) => Math.abs(z - AISLE) > 2 : undefined;
    this.rows.arrange(0, picture, eye, pix, fine, tier > 1 ? 4 : 3, behind); this.rows.arrange(1, mirror, eye, mirrorPix, mirrorPix, 2, behind);
  }

  /** The big screen rises out of the floor when the story starts; the workstation comes out of the dark. */
  private furnish(k: number) {
    const y = -(1 - k) * (BIG.y + BIG.h / 2 + 0.1);
    this.big.position.y = y; this.consoleLit.mesh.position.y = BIG.y + y; this.big.visible = this.consoleLit.mesh.visible = k > 0.001;
    const g = smooth(k * 1.6); this.deskMat.uniforms.uGhost!.value = g; this.desk.visible = g > 0.01; this.deskLit.mesh.visible = g > 0.5;
  }
  /** Lamps come on one by one from the far end; seen from above they are left out. */
  private light(c: Clock, dim: number, lamps = dim) {
    const a = this.lamps.array as Float32Array, s = c.intro;
    for (let k = 0; k < a.length; k++) {
      const t = s - (0.25 + (a.length - 1 - k) * 0.12);
      a[k] = t <= 0 ? 0 : t < 0.1 ? 1.3 : t < 0.16 ? 0.15 : Math.min(1, 0.7 + t);
    }
    this.lamps.needsUpdate = true;
    const above = 1 - smooth(seg(this.e.cam.position.y, 3.7, 4.45));
    this.lampMesh.visible = above > 0.01;
    this.lampGain.value = 3 * above * lamps; this.beamGain.value = 0.034 * above * lamps;
    this.e.shared.uLight!.value = mix(0.1, 1, smooth(seg(s, 0.3, 1.9))) * dim;
  }
  private haze() { const v = this.e.cam.position.distanceTo(this.v.set(0, 1, -3)); this.e.shared.uFog!.value.w = this.fogBase * Math.min(1, 15 / v); }

  // ---------------------------------------------------------------- the hero and the forty days
  readonly story: Part = {
    world: this, shots: STORY, caps: DAYS,
    update: (p, c) => {
      const { t: T } = this;
      this.racks(p, c); this.light(c, 1); this.haze(); this.furnish(smooth(seg(p, 0.03, 0.135)));
      this.solid.uniforms.uTop!.value = 1.2; this.solid.uniforms.uPath!.value.w = 1;
      const L = this.path.length, run = (a: number, b: number) => seg(p, a, b);
      // the opening: one release runs along the row; later one now and then
      const hero = 1 - smooth(seg(p, 0.015, 0.06)), idle = Math.max(0, c.intro - INTRO), loop = (c.t % 7) / 7;
      const s0 = c.intro < INTRO ? mix(-1, 17.5, seg(c.intro, 1.35, 3.5) ** 1.15) : -1;
      this.path.pulse(0, s0, 1.4, c.intro < INTRO ? hero : 0, 1);
      this.path.pulse(1, mix(-1, L, loop), 1.1, idle > 1 ? 0.5 * hero : 0, 0);
      this.path.reach(-1, c.intro < INTRO ? s0 : 999);
      // day 0: the release goes past all three and nothing is installed; day 2: it is delivered
      const d0 = run(0.18, 0.3), d2 = run(0.4, 0.492);
      this.path.pulse(2, mix(-1, L * 0.86, d0), 1.6, d0 > 0 && d0 < 1 ? 0.9 : 0, 1);
      const x2 = mix(5.4, 16.6, d2); this.path.pulse(3, x2, 1.3, d2 > 0 && d2 < 1 ? 1 : 0, 1);
      // in the aisle the line would run through the text of a portrait window
      const calm = c.tall ? 1 - 0.85 * smooth(run(0.545, 0.565)) * (1 - smooth(run(0.655, 0.68))) : 1;
      // day 5: what the running applications say travels back to Aftory
      const d5 = run(0.555, 0.67);
      if (d5 > 0 && d5 < 1) { this.path.pulse(2, mix(L + 1, 12, d5), -2.2, calm, 0); this.path.pulse(3, mix(L - 4, 8, d5), -2.2, 0.8 * calm, 0); }
      this.path.level(mix(0.62, 0.5, smooth(run(0.03, 0.12))) * calm);
      this.branch.level(0.45 * smooth(run(0.06, 0.14))); this.home.level(0.45 * smooth(run(0.06, 0.14)));
      const w0 = run(0.24, 0.3), w2 = run(0.36, 0.385);
      this.branch.pulse(0, mix(-0.5, this.branch.length, w0), 0.8, w0 > 0 && w0 < 1 ? 0.9 : 0, 1);
      this.branch.pulse(1, mix(-0.5, this.branch.length, w2), 0.8, w2 > 0 && w2 < 1 ? 0.9 : 0, 1);
      const h = (c.t * 0.35) % 1, talk = smooth(run(0.56, 0.6)) * (1 - smooth(run(0.7, 0.74)));
      this.home.pulse(0, mix(0, this.home.length, h), 0.6, talk, 0); this.home.pulse(1, mix(0, this.home.length, (h + 0.5) % 1), 0.6, talk, 0);
      this.path.point(x2, this.v); this.v.y = 0.05; this.sparks[0]!.show(this.v, d2 > 0 && d2 < 1 ? 0.55 * Math.sin(Math.min(1, d2 * 6) * 1.57) : 0, [0.6, 0.78, 1]);

      // the workstation
      const ws = installation(p, 2), g = this.deskMat.uniforms.uState!.value as Vector4, o = [0, 0, 0, 0], k = smooth(seg(p, 0.05, 0.12));
      blend(GLOW.off, GLOW[ws.state], k, o);
      if (ws.state === 'stale') { const f = seg(p, 0.855, 0.885); blend(GLOW.fixed, GLOW.stale, smooth(f), o); if (f < 1) o[3]! *= 0.6 + 0.4 * Math.sign(Math.sin(f * 40)); }
      g.set(o[0]!, o[1]!, o[2]!, o[3]!);
      deskView(this.monitor, T, ws); this.deskLit.u.uOn!.value = seg(p, 0.05, 0.1);
      // where the screens pass behind the text they go dark: as the camera leaves for the row, and while the rack is told
      const back = 1 - 0.85 * Math.max(smooth(run(0.376, 0.392)) * (1 - smooth(run(0.5, 0.54))), smooth(run(0.685, 0.71)) * (1 - smooth(run(0.797, 0.82))));
      this.deskLit.u.uGain!.value = (ws.state === 'stale' ? mix(1.3, 0.5, smooth(seg(p, 0.86, 0.9))) : 1.3) * back;

      // Aftory's view of the same three
      const day = DAYS.reduce((a, [f], i) => (p >= f - 0.01 ? i : a), 0);
      const rows = [0, 1, 2].map((i) => installation(p, i)); consoleView(this.console, T, beats[day]!.day, rows);
      rows.forEach((r, i) => { const y = CONSOLE.row[0] + i * CONSOLE.row[1]; this.consoleLit.row(i, (y + 4) / CONSOLE.h, (y + 87) / CONSOLE.h, r.flash * 0.34, r.state === 'fixed' ? 0 : 1); });
      this.consoleLit.veil(0, 0, 0, 1, 1, 0);
      this.consoleLit.u.uOn!.value = seg(p, 0.115, 0.16);
      this.consoleLit.u.uGain!.value = 1.7 * back; this.bigMat.uniforms.uGain!.value = 2.4 * seg(p, 0.1, 0.13) * back;

      // Afi
      let mood: Mood = 'idle', at: V3 | null = seen, wake = 1, hop = 0;
      if (!story(p)) {
        const s = c.intro; wake = smooth(seg(s, 2.95, 3.4)); mood = s < 3.1 ? 'sleep' : s < 3.55 ? 'idle' : s < 4.9 ? 'happy' : 'idle';
        hop = Math.max(0, Math.sin(seg(s, 3.5, 3.95) * Math.PI)) * 0.34;
        at = s < 3.6 ? [2, 0.4, 2] : [seen[0] + 2.4 + c.pointer[0] * 5, seen[1] - c.pointer[1] * 2.6, seen[2]];
      } else if (p < 0.17) at = [-1.5, 0.6, 3];
      else if (p < 0.33) { mood = p < 0.31 ? 'focus' : 'idle'; this.path.point(mix(-1, L * 0.86, d0), this.v); at = [this.v.x, 0, this.v.z]; }
      else if (p < 0.5) { this.path.point(x2, this.v); at = [this.v.x, 0, this.v.z]; mood = 'focus'; }
      else if (p < 0.728) { mood = 'happy'; at = [2.4, 2.2, 5]; hop = Math.max(0, Math.sin(seg(p, 0.69, 0.705) * Math.PI)) * 0.2; }
      else if (p < 0.81) { mood = 'shock'; at = [1.6, 1.2, 1.4]; hop = Math.max(0, Math.sin(seg(p, 0.728, 0.738) * Math.PI)) * 0.42; }
      else at = [WS.x, 1, WS.z];
      this.afi.update(c.t, c.dt, mood, at, wake, hop);
      this.e.shared.uBlob!.value.set(0.02, RACK.h, 0.1, 0.42);
      const cap = smooth(seg(p, 0.13, 0.18)) * (1 - smooth(seg(p, 0.925, 0.945)));
      this.told = 0; if (p > 0.9) this.say(3);
      return { fade: 0, shade: c.tall ? [0, 0, cap * 0.97, hero * 0.3] : shadeFor(Math.max(hero * 0.84, cap * 0.93), false) };
    },
    tags: [
      // the workstation stands in front of the big screen, so on day 0 its name is below it
      ...([['cloud', 0, [3.6, 2.72, AISLE + 1.5], [0.165, 0.285], [0.6, 0.655]], ['server', 1, [2.4, 2.32, 0.4], [0.165, 0.285], [0.7, 0.805]],
        ['ws0', 2, [WS.x + 0.1, 0.02, WS.z + 0.36], [0.165, 0.285]], ['ws', 2, [WS.x + 0.05, 1.62, WS.z], [0.82, 0.925]]] as [string, number, V3, ...[number, number][]][]).map(([key, i, at, ...when]): Tag => ({
        key, at: () => at, show: (p) => when.some(([a, b]) => p > a && p < b), state: (p) => installation(p, i),
      })),
      { key: 'rel', at: (p) => { this.path.point(p < 0.35 ? mix(-1, this.path.length * 0.86, seg(p, 0.18, 0.3)) : mix(5.4, 16.6, seg(p, 0.4, 0.492)), this.v); return [this.v.x, 0.16, this.v.z]; }, show: (p) => (p > 0.185 && p < 0.268) || (p > 0.408 && p < 0.485) },
    ],
  };

  // ---------------------------------------------------------------- published is not confirmed
  private say(confirmed: number) { if (this.said !== confirmed) { this.said = confirmed; verdict.tell?.(confirmed); } }
  readonly verdict: Part = {
    world: this, shots: VERDICT, after: 'story', busy: false,
    update: (p, c) => {
      const { t: T } = this, breathe = 0.5 + 0.5 * Math.sin(c.t * 1.7);
      // the days are told once more, by the clock: it starts when the section is in place and is over in a few seconds
      const gone = Math.min(0.1, Math.max(0, c.t - this.last)); this.last = c.t;
      if (p < -0.4) this.told = 0; else if (this.told || p > -0.05) this.told += gone;
      const s = this.told, [srv, ws] = LOST, lost = Number(s > srv) + Number(s > ws), out = [0, seg(s, srv, srv + 1.1), seg(s, ws, ws + 0.5)] as const;
      this.verdict.busy = s > 0 && s < ws + 1.2; this.say(3 - lost);
      // day 40 is still in the picture when the camera leaves it; then the lights of day 5 come back, from the front to the far end
      const on = seg(p, -0.8, -0.16), beat = on < 0.3 && !s ? 4 : 2 + lost, dim = 1 + 0.25 * smooth(on) - 0.56 * smooth(out[1]) - 0.37 * smooth(out[2]);
      // the lamps above give way to the counts, and with every confirmation that is lost the hall gets darker
      this.light({ ...c, intro: 99 }, dim, (1 - 0.8 * smooth(on)) * dim); this.haze();
      const far = this.e.shared.uFogB!.value as Vector4, near = this.e.shared.uFog!.value as Vector4, w = this.e.day ? 1 : Math.min(1, 0.4 + 0.6 * dim); far.set(far.x * w, far.y * w, far.z * w, far.w); near.set(near.x * w, near.y * w, near.z * w, near.w);
      this.furnish(1); this.solid.uniforms.uTop!.value = mix(1.2, 5, on); this.solid.uniforms.uPath!.value.w = 1 - 0.8 * smooth(out[1]);
      this.rows.each(0, FRONT.length, (x, _z, n, o) => {
        blend(GLOW.affected, GLOW.fixed, smooth(seg(on * 1.5 - x / 16, 0, 0.3)), o);
        const q = s - srv - (13 - n) * 0.055;
        if (q > 0) { const k = falter(q); blend([...o] as unknown as Glow, GLOW.affected, smooth(seg(q, 0.25, 0.6)), o); o[3] = Math.max(k, 0.012 + 0.012 * breathe); }
      });
      this.rows.each(FRONT.length, RACKS.length, (x, z, _i, o) => {
        const h = Math.abs(Math.sin(x * 91.3 + z * 17.7) * 43758.5) % 1;
        blend(GLOW.off, GLOW.fixed, h > 0.93 ? 0.1 : 0.86 + 0.06 * Math.sin(c.t * (0.6 + h) + h * 40), o);
        // the one that is left shines through the dark
        o[3]! *= 1 + 0.55 * out[1] + 0.75 * out[2];
      });
      const st = this.deskMat.uniforms.uState!.value as Vector4, o = [0, 0, 0, 0], q = s - ws, back = smooth(seg(on, 0.25, 0.5));
      blend(GLOW.stale, GLOW.fixed, back, o); if (q > 0) { blend(o as unknown as Glow, GLOW.stale, smooth(seg(q, 0.25, 0.6)), o); o[3] = Math.max(falter(q), 0.16); } st.set(o[0]!, o[1]!, o[2]!, o[3]!);
      const b = beats[beat]!, rows = b.nodes.map((state, i) => ({ state, version: b.versions[i]!, flash: 0 }));
      deskView(this.monitor, T, rows[2]!); this.deskLit.u.uOn!.value = 1; this.deskLit.u.uGain!.value = mix(0.5, 1.3, back) * (q > 0 ? Math.max(falter(q), 0.34) : 1);
      consoleView(this.console, T, b.day, rows); this.consoleLit.veil(0, 0, 0, 1, 1, 0); this.consoleLit.u.uOn!.value = 1; this.consoleLit.u.uGain!.value = 1.7; this.bigMat.uniforms.uGain!.value = 2.4;
      [0, srv, ws].forEach((at, i) => { const y = CONSOLE.row[0] + i * CONSOLE.row[1]; this.consoleLit.row(i, (y + 4) / CONSOLE.h, (y + 87) / CONSOLE.h, i && s > at ? (1 - seg(s, at, at + 0.7)) * 0.5 : 0, 1); });
      // what the running applications say travels to Aftory for as long as they say it
      const L = this.path.length;
      this.path.level(0.5); this.branch.level(0.45 * (1 - 0.8 * out[2])); this.home.level(0.45);
      for (let i = 0; i < 4; i++) this.path.pulse(i, mix(L - 1, 13, (c.t * 0.09 + i / 4) % 1), -1.8, on, 0);
      this.branch.pulse(0, mix(this.branch.length, 0, (c.t * 0.5) % 1), -0.7, on * (1 - seg(s, ws, ws + 0.2)), 0); this.branch.pulse(1, 0, 1, 0, 0);
      const h = (c.t * 0.35) % 1; this.home.pulse(0, mix(0, this.home.length, h), 0.6, on, 0); this.home.pulse(1, mix(0, this.home.length, (h + 0.5) % 1), 0.6, on, 0);
      this.sparks.forEach((x) => x.show([0, 0, 0], 0));
      const mood: Mood = s > srv && s < srv + 1 ? 'shock' : on > 0.6 && s < srv ? 'happy' : 'idle';
      this.afi.update(c.t, c.dt, mood, s > ws - 0.1 ? [WS.x, 1, WS.z] : s > srv ? [2.4, 1.2, 1.4] : [1.4 + c.pointer[0] * 5, 1.9 + c.pointer[1] * 2, 7], 1, Math.max(0, Math.sin(seg(s, srv, srv + 0.42) * Math.PI)) * 0.42);
      this.e.shared.uBlob!.value.set(0.02, RACK.h, 0.1, 0.42);
      return { fade: 0, shade: [0, 0, 0, 0.9 * smooth(seg(p, -0.8, -0.1))] };
    },
    tags: ([[[-0.4, 2.1, AISLE + 1.5], [0.4, 2.3, AISLE + 1.5]], [[4.9, 2.1, 0.3], [2.6, 2.1, 0.3]], [[WS.x - 0.1, 1.46, WS.z], [WS.x + 0.42, 0.02, WS.z + 0.6]]] as [V3, V3][]).map(([wide, tall], i): Tag => ({
      key: `v${i}`, at: (_, c) => (c.tall ? tall : wide), show: (p) => p > -0.08 && p < 1.3,
      state: () => { const b = beats[2 + (i && this.told > LOST[i - 1]! ? i : 0)]!; return { state: b.nodes[i]!, version: b.versions[i]! }; },
    })),
  };

  // ---------------------------------------------------------------- all installations from above
  readonly fleet: Part = {
    world: this, shots: FLEET,
    update: (p, c) => {
      const calm = { ...c, intro: 99 }; this.light(calm, 1); this.haze(); this.furnish(1);
      this.solid.uniforms.uTop!.value = 5; this.solid.uniforms.uPath!.value.w = 1; this.e.shared.uLight!.value = 1;
      const grow = seg(p, -0.25, 0.75), twinkle = c.t * 0.8;
      const each = (x: number, z: number, _i: number, o: number[]) => {
        // the picture fills in from the front as installations report; some never do
        const h = Math.abs(Math.sin(x * 57.31 + z * 23.17) * 43758.5) % 1, r = Math.hypot(x + 0.5, z - 1) / 26, k = smooth(seg(grow * 1.35 - r, 0, 0.12));
        const s: Glow = h < 0.7 ? GLOW.fixed : h < 0.82 ? GLOW.pending : h < 0.88 ? GLOW.affected : h < 0.94 ? GLOW.stale : GLOW.unknown;
        blend(GLOW.unknown, s, k, o); o[3]! *= 0.88 + 0.12 * Math.sin(twinkle * (1 + h) + h * 40) + (k > 0 && k < 1 ? 0.9 : 0);
      };
      this.rows.each(0, RACKS.length, each);
      const mark = (o: number[], s: Glow) => { for (let i = 0; i < 4; i++) o[i] = s[i]!; };
      this.rows.each(DARK, DARK + 1, (x, z, i, o) => { each(x, z, i, o); mark(o, GLOW.affected); });
      const st = this.deskMat.uniforms.uState!.value as Vector4; st.set(...GLOW.stale);
      deskView(this.monitor, this.t, { state: 'stale', version: '4.2.1' }); this.deskLit.u.uOn!.value = 1; this.deskLit.u.uGain!.value = 0.8;
      this.consoleLit.u.uOn!.value = 1; this.consoleLit.u.uGain!.value = 1.7; this.bigMat.uniforms.uGain!.value = 2.4; consoleView(this.console, this.t, 40, [0, 1, 2].map((i) => installation(0.92, i))); this.consoleLit.veil(0, 0, 0, 1, 1, 0); for (let i = 0; i < 3; i++) this.consoleLit.row(i, 0, 0, 0);
      const L = this.path.length;
      for (let i = 0; i < 4; i++) this.path.pulse(i, mix(L + 2, -2, ((c.t * 0.07 + i / 4) % 1)), -1.6, 0.9, i === 0 ? 1 : 0);
      this.path.level(0.5); this.branch.level(0.4); this.home.level(0.4); this.sparks.forEach((s) => s.show([0, 0, 0], 0));
      this.afi.update(c.t, c.dt, 'idle', [mix(4, -6, seg(p, 0, 1)), 0, -4], 1);
      this.e.shared.uBlob!.value.set(0.02, RACK.h, 0.1, 0.42);
      return { fade: 1 - smooth(seg(p, -0.34, -0.12)), shade: shadeFor(0.8, c.tall) };
    },
    tags: [
      { key: 'f-cloud', at: (_, c) => [c.tall ? -0.4 : 4.5, 2.3, AISLE + 1.5], show: (p) => p > 0.06 },
      { key: 'f-server', at: () => [3 * W, 2.2, 0.3], show: (p) => p > 0.26 },
      { key: 'f-ws', at: () => [WS.x, 1.6, WS.z], show: (p) => p > 0.46 },
    ],
  };
}
const story = (p: number) => p > 0.012;
