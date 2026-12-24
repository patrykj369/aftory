// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The objects of the set. Generic machined forms: no vendor's shape, logo or
// model is copied, and nothing is downloaded.
import { Geo, LIT, PAT, lin, type Mat } from './geo';
import afiSource from '../../../../assets/mascot/afi.json';

const M = {
  shell: { c: lin('#3d444f'), r: 0.4, m: 0.92, p: PAT.grain },
  frame: { c: lin('#6a7482'), r: 0.3, m: 0.96, p: PAT.brushed },
  dark: { c: lin('#07080b'), r: 0.8, m: 0.2, ao: 0.5 },
  bezel: { c: lin('#7d8897'), r: 0.3, m: 0.96, p: PAT.brushed },
  caddy: { c: lin('#8f9baa'), r: 0.34, m: 0.95, p: PAT.hex },
  caddy2: { c: lin('#6a7584'), r: 0.38, m: 0.95, p: PAT.hex },
  latch: { c: lin('#aab6c6'), r: 0.26, m: 0.98 },
  grille: { c: lin('#66707e'), r: 0.4, m: 0.95, p: PAT.hex },
  slots: { c: lin('#5c6674'), r: 0.4, m: 0.95, p: PAT.slots },
  ports: { c: lin('#4b5563'), r: 0.42, m: 0.9, p: PAT.ports },
  bar: { c: [1, 1, 1], r: 0.4, m: 0, e: LIT.bar },
  top: { c: lin('#0a0f18'), r: 0.5, m: 0.2, e: LIT.top },
  glow: { c: [0.3, 0.56, 1], r: 0.4, m: 0, e: LIT.glow },
  body: { c: lin('#4a535f'), r: 0.34, m: 0.95, p: PAT.brushed },
  plate: { c: lin('#2c333d'), r: 0.42, m: 0.92, p: PAT.grain },
  bright: { c: lin('#c3ccd8'), r: 0.2, m: 0.98 },
  black: { c: lin('#090c12'), r: 0.22, m: 0.1 },
  desk: { c: lin('#39424f'), r: 0.5, m: 0.6, p: PAT.grain },
} satisfies Record<string, Mat>;

export const U = 0.04445;
export const RACK = { w: 0.6, d: 1.07, h: 2.02, y0: 0.075, zf: 0.5 };
const IN = 0.4826; // 19 inches

/** How closely a rack is looked at: 4 with rounded edges, 3 with plain ones, 2 only the fronts of its
 *  parts, 1 the rhythm of its units and lights, 0 less of the same for the far rows. */
export type Detail = 0 | 1 | 2 | 3 | 4;
let level: Detail = 4;
const B = (r: number) => (level > 3 ? r : 0), F = (r: number) => (level > 2 ? r : 0);
/** Faces of a small part that nobody sees: its back, and from further away its sides. */
const back = () => ({ skip: level > 2 ? 'z' : 'zxXyY' });
type Unit = (g: Geo, y: number, z: number) => number;
const chassis = (g: Geo, y: number, h: number, z: number, m: Mat = M.bezel) => {
  g.box(0, y + h / 2, z - 0.2, IN, h - 0.0016, 0.4, B(0.0016), { ...m, p: PAT.none, ao: 0.75 }, back());
  for (const s of [-1, 1]) {
    g.box(s * (IN / 2 - 0.0125), y + h / 2, z + 0.004, 0.023, h - 0.003, 0.012, B(0.0022), m, back());
    g.box(s * (IN / 2 - 0.0125), y + h / 2, z + 0.014, 0.007, h * 0.55, 0.014, B(0.003), M.latch, back());
  }
  // the unit's own state light on its right ear, activity on the left
  g.led(IN / 2 - 0.0125, y + h - 0.0085, z + 0.0113, 0.012, 0.0032, LIT.state);
  g.led(-IN / 2 + 0.0125, y + h - 0.0085, z + 0.0113, 0.006, 0.003, LIT.busy);
};
const small: Unit = (g, y, z) => { // 2U, 24 narrow drives
  const h = 2 * U, n = 24, p = 0.01755; chassis(g, y, h, z);
  for (let i = 0; i < n; i++) {
    const x = (i - (n - 1) / 2) * p;
    g.box(x, y + h / 2 + 0.004, z + 0.005, p - 0.0014, h - 0.021, 0.013, B(0.0014), i % 7 === 3 ? M.caddy2 : M.caddy, back());
    g.box(x, y + 0.0085, z + 0.0075, p - 0.0014, 0.0125, 0.017, B(0.0018), M.latch, back());
    g.led(x - 0.003, y + h - 0.0095, z + 0.0117, 0.003, 0.0034, LIT.idle);
  }
  return 2;
};
const large: Unit = (g, y, z) => { // 2U, 12 wide drives
  const h = 2 * U, px = 0.1064, py = (h - 0.007) / 3; chassis(g, y, h, z);
  for (let r = 0; r < 3; r++) for (let i = 0; i < 4; i++) {
    const x = (i - 1.5) * px, yy = y + 0.0035 + py * (r + 0.5);
    g.box(x, yy, z + 0.005, px - 0.0022, py - 0.002, 0.014, B(0.002), (r + i) % 5 === 1 ? M.caddy2 : M.caddy, back());
    g.box(x + px * 0.36, yy, z + 0.008, 0.016, py - 0.004, 0.017, B(0.002), M.latch, back());
    g.led(x - px * 0.44, yy + 0.004, z + 0.0122, 0.004, 0.003, LIT.idle);
  }
  return 2;
};
const slim: Unit = (g, y, z) => { // 1U, 8 drives and a grille
  const h = U, px = 0.052; chassis(g, y, h, z);
  for (let i = 0; i < 4; i++) for (let r = 0; r < 2; r++) {
    const x = -0.19 + i * px, yy = y + 0.0128 + r * 0.0188;
    g.box(x, yy, z + 0.005, px - 0.002, 0.0172, 0.013, B(0.0016), M.caddy, back());
    g.led(x - 0.0205, yy + 0.0035, z + 0.0117, 0.0032, 0.0028, LIT.idle);
  }
  g.box(0.114, y + h / 2, z + 0.003, 0.218, h - 0.009, 0.008, B(0.0016), M.grille, back());
  return 1;
};
const swich: Unit = (g, y, z) => { // 1U switch, 48 ports
  const h = U; chassis(g, y, h, z);
  g.box(-0.022, y + h / 2, z + 0.004, 0.38, 0.0334, 0.01, B(0.0012), M.ports, { ...back(), uv: [0.0079 * 24, 0.0162] });
  for (let i = 0; i < 4; i++) g.box(0.183 + (i % 2) * 0.017, y + 0.0135 + Math.floor(i / 2) * 0.0172, z + 0.006, 0.0145, 0.0125, 0.014, B(0.0012), M.dark, back());
  return 1;
};
const store: Unit = (g, y, z) => { // 4U storage behind a perforated door
  const h = 4 * U; chassis(g, y, h, z);
  g.box(0, y + h / 2, z + 0.006, 0.43, h - 0.012, 0.016, F(0.004), M.grille, back());
  g.box(0, y + h / 2, z + 0.0145, 0.09, 0.03, 0.004, B(0.0015), M.latch, back());
  for (let i = 0; i < 5; i++) g.led(-0.19 + i * 0.011, y + 0.017, z + 0.0147, 0.005, 0.003, LIT.idle);
  return 4;
};
const blank = (u: number): Unit => (g, y, z) => {
  const h = u * U;
  g.box(0, y + h / 2, z, IN, h - 0.0016, 0.006, B(0.0016), u > 1 ? M.slots : M.shell, back());
  return u;
};
const LAYOUT: Unit[][] = [
  [store, large, small, slim, slim, small, large, blank(2), small, small, slim, slim, large, small, small, blank(1), store, small, slim, swich, blank(1), swich],
  [small, small, large, slim, slim, store, small, blank(1), large, large, slim, slim, small, small, blank(2), small, large, store, slim, swich, blank(1), swich],
  [large, large, small, store, slim, slim, small, small, blank(1), small, large, slim, slim, blank(2), small, small, large, small, large, slim, swich, blank(1), swich],
];

/** A server rack: frame, side walls, 42 units and the state bar on its front post. */
export function rack(kind = 0, detail: Detail = 4) {
  const g = new Geo(), { w, d, h, y0, zf } = RACK, near = detail > 0;
  level = detail;
  g.seed = 1 + kind * 977;
  const zc = zf - d / 2;
  for (const s of [-1, 1]) {
    g.box(s * (w / 2 - 0.012), h / 2, zc, 0.024, h - 0.02, d - 0.05, F(0.006), M.shell, { skip: s > 0 ? 'x' : 'X' });
    g.box(s * (w / 2 - 0.0285), h / 2, zf, 0.057, h, 0.05, F(0.007), M.frame);
    if (near) g.box(s * (w / 2 - 0.0285), h / 2, zf - d, 0.057, h, 0.04, F(0.006), M.frame);
  }
  g.box(0, h - 0.022, zc, w, 0.044, d, F(0.009), { ...M.shell, c: lin('#262c35'), r: 0.5 });
  if (near) {
    g.box(0, h + 0.001, zc - 0.06, w - 0.14, 0.006, d - 0.36, B(0.002), { ...M.shell, c: lin('#1c2129'), p: PAT.hex }, { skip: 'yY' });
    for (const x of [-0.13, 0.13]) g.box(x, h + 0.004, zc - 0.08, 0.18, 0.01, 0.62, B(0.004), { ...M.plate, c: lin('#14181f') }, { skip: 'y' });
    g.box(0, 0.034, zc, w, 0.068, d, F(0.008), M.shell);
  }
  // the same state seen from above
  g.box(0, h + 0.002, zf - 0.03, w - 0.13, 0.008, 0.022, F(0.002), M.top, { skip: 'y' });
  g.box(0, h / 2, zf - 0.09, w - 0.11, h - 0.1, 0.004, 0, M.dark, { skip: 'zxXyY' });
  // the back: two perforated doors with their handles
  for (const s of [-1, 1]) {
    g.box(s * 0.136, h / 2, zf - d + 0.004, 0.266, h - 0.16, 0.022, B(0.005), { ...M.grille, c: lin('#59636f') }, { skip: 'Z' });
    if (near) g.box(s * 0.03, h * 0.52, zf - d - 0.012, 0.014, 0.22, 0.014, B(0.004), M.latch);
  }
  // the state bar: one glance says whether this machine has proved the fix
  g.box(-w / 2 + 0.0285, h / 2, zf + 0.0245, 0.019, h - 0.155, 0.004, F(0.001), M.dark, { skip: 'z' });
  g.box(-w / 2 + 0.0285, h / 2, zf + 0.0262, 0.0115, h - 0.17, 0.003, F(0.0008), M.bar, { skip: 'z', uv: [0, h / 2] });
  let y = y0; const top = y0 + 42 * U;
  if (detail > 1) {
    for (const f of LAYOUT[kind % LAYOUT.length]!) { if (y > top - U * 0.9) break; y += f(g, y, zf - 0.022) * U; }
    while (y < top - U * 0.5) y += blank(1)(g, y, zf - 0.022) * U;
  } else {
    // far away: the rhythm of the units and their lights, without the drives; the fewer lights, the larger
    const k = near ? 1 : 3;
    for (let u = 0; u < 21; u++, y += 2 * U) {
      g.box(0, y + U, zf - 0.02, IN, 2 * U - 0.004, 0.01, 0, u % 5 === 2 ? M.slots : M.caddy2, { skip: 'zxXyY' });
      if (u % k) continue;
      g.led(IN / 2 - 0.0125, y + 2 * U - 0.01, zf - 0.013, 0.013, 0.004 * k, LIT.state);
      for (let i = 0; i < (near ? 3 : 1); i++) g.led(-0.19 + ((u * 7 + i * 5) % 17) * 0.021, y + 0.03 + (i % 2) * 0.03, zf - 0.013, 0.004 * k, 0.004 * k, LIT.idle);
    }
  }
  return g.build();
}

export const TRAY = 2.42;
/** A length of cable tray hung above a row. */
export function tray() {
  const g = new Geo();
  for (const z of [-0.2, 0.2]) g.box(0, 0, z, TRAY, 0.07, 0.012, 0, M.frame);
  for (let i = 0; i < 9; i++) g.box((i - 4) * 0.27, -0.022, 0, 0.022, 0.014, 0.4, 0, M.shell);
  [[-0.12, 0.03], [-0.05, 0.034], [0.03, 0.026], [0.11, 0.032]].forEach(([z, r], i) => g.box(0, r! / 2 - 0.012, z!, TRAY, r!, r! * 1.3, r! * 0.3, i === 1 ? { c: lin('#17356e'), r: 0.6, m: 0 } : { c: lin('#1a222f'), r: 0.6, m: 0 }));
  for (const z of [-0.2, 0.2]) g.box(-TRAY / 2 + 0.1, 0.62, z, 0.01, 1.2, 0.01, 0, M.frame);
  return g.build();
}

// ---------------------------------------------------------------- a server of one's own
/** The services Aftory starts, in this order (deploy/compose.yaml), and how many units each takes in the cabinet. */
export const SERVICES = [['db', store, 4], ['migrate', slim, 1], ['api', large, 2], ['worker', small, 2], ['web', swich, 1]] as const satisfies readonly (readonly [string, Unit, number])[];
export const CABINET = { w: 0.62, h: 0.665, d: 0.86, y0: 0.1 };
/** The middle of each service's place, from the floor, and half its height. */
export const PLACES = SERVICES.map(([, , u], i) => ({ y: CABINET.y0 + (SERVICES.slice(0, i).reduce((s, [, , n]) => s + n, 0) + u / 2) * U, half: (u * U) / 2 }));
/** A low cabinet, open at the front, with a rail for every service and a state bar on its post. */
export function cabinet() {
  const g = new Geo(), { w, h, d, y0 } = CABINET, z = d / 2;
  level = 4;
  for (const s of [-1, 1]) {
    g.box(s * (w / 2 - 0.01), (h + 0.045) / 2, 0, 0.02, h - 0.045, d - 0.05, 0.004, M.shell);
    g.box(s * (w / 2 - 0.031), (h + 0.045) / 2, z - 0.025, 0.062, h - 0.045, 0.05, 0.008, M.frame);
    g.box(s * (w / 2 - 0.031), (h + 0.045) / 2, 0.025 - z, 0.062, h - 0.045, 0.05, 0.008, M.frame);
    for (const f of [-1, 1]) g.lathe(s * (w / 2 - 0.05), f * (z - 0.07), [[0.0001, 0], [0.026, 0], [0.028, 0.004], [0.028, 0.012], [0.012, 0.018], [0.012, 0.05]], M.bright, 28);
    // rails: what an empty cabinet shows
    PLACES.forEach(({ y, half }) => g.box(s * (IN / 2 - 0.004), y - half + 0.004, -0.02, 0.018, 0.006, d - 0.16, 0.002, M.bright));
    for (let i = 0; i < 22; i++) g.box(s * (IN / 2 + 0.0095), y0 + (i + 0.5) * U / 2, z - 0.022, 0.011, 0.0075, 0.05, 0.0008, M.dark);
  }
  g.box(0, h - 0.018, 0, w, 0.036, d, 0.009, M.shell); g.box(0, 0.072, 0, w, 0.05, d, 0.009, M.shell);
  // the lid: a sheet with holes in a shallow frame, and a line of light along its front edge
  g.slab(0, h + 0.003, -0.02, w - 0.09, d - 0.12, 0.008, 0.03, 0.003, M.plate, { flat: true });
  g.box(0, h - 0.018, z + 0.0015, w - 0.16, 0.005, 0.004, 0.0012, M.dark);
  g.box(0, h - 0.018, z + 0.0032, w - 0.17, 0.0036, 0.003, 0.001, { c: [1, 1, 1], r: 0.4, m: 0, e: LIT.rim });
  g.box(0, h / 2 + 0.02, 0.03 - z, w - 0.1, h - 0.12, 0.004, 0, { ...M.dark, ao: 0.35 });
  // the state bar on the left post
  g.box(-w / 2 + 0.031, y0 + 0.24, z + 0.0015, 0.016, 0.45, 0.004, 0.001, M.dark);
  g.box(-w / 2 + 0.031, y0 + 0.24, z + 0.0032, 0.0085, 0.436, 0.003, 0.0008, M.bar, { uv: [0, 1.05] });
  return g.build();
}
/** One service as the unit that slides into its place: its front at z = 0, a closed box with a perforated lid behind it. */
export function service([, front, u]: (typeof SERVICES)[number]) {
  const g = new Geo(), h = u * U, d = 0.66;
  level = 4; g.seed = 1 + u * 131;
  g.box(0, h / 2, -d / 2 - 0.004, IN - 0.036, h - 0.005, d, 0.003, M.body);
  g.box(0, h - 0.002, -d / 2 - 0.02, IN - 0.05, 0.003, d - 0.1, 0.001, M.shell);
  for (const x of [-0.115, 0.115]) g.box(x, h - 0.0005, -0.33, 0.19, 0.0022, 0.3, 0.0006, M.grille);
  for (const s of [-1, 1]) g.box(s * (IN / 2 - 0.012), h / 2, -d / 2, 0.008, Math.min(0.03, h * 0.5), d - 0.02, 0.002, M.bright);
  front(g, 0, 0);
  // a line of light under its front: on while the service runs
  g.box(0, 0.0042, 0.0165, IN - 0.05, 0.0046, 0.004, 0.0012, { c: [1, 1, 1], r: 0.4, m: 0, e: LIT.rim });
  return g.build();
}

// ---------------------------------------------------------------- the workstation and the big screen
export const DESK = { screen: { w: 0.92, h: 0.54, x: 0.06, y: 1.13, z: 0.012 }, top: 0.74 };
/** A desk with a monitor (its picture is a separate mesh) and a computer with a state bar. */
export function desk() {
  const g = new Geo(), { screen: s, top } = DESK;
  g.slab(0, top - 0.018, 0.1, 1.9, 0.86, 0.036, 0.03, 0.008, M.desk, { flat: true });
  for (const x of [-0.84, 0.84]) {
    g.box(x, (top - 0.036) / 2, 0.1, 0.05, top - 0.036, 0.05, 0.006, M.frame);
    g.box(x, 0.014, 0.1, 0.07, 0.028, 0.74, 0.008, M.frame);
  }
  g.box(0, top - 0.12, -0.2, 1.64, 0.1, 0.02, 0.004, M.plate);
  g.slab(s.x, s.y, s.z - 0.02, s.w + 0.03, s.h + 0.03, 0.034, 0.018, 0.008, M.plate, { face: M.black });
  g.box(s.x, top + 0.13, -0.05, 0.05, 0.3, 0.022, 0.006, M.frame);
  g.slab(s.x, top + 0.007, -0.02, 0.3, 0.2, 0.014, 0.03, 0.005, M.frame, { flat: true });
  // keyboard and mouse
  g.slab(-0.02, top + 0.011, 0.35, 0.44, 0.14, 0.02, 0.014, 0.006, M.plate, { flat: true });
  for (let r = 0; r < 4; r++) for (let i = 0; i < 14; i++) g.box(-0.02 + (i - 6.5) * 0.0295, top + 0.025, 0.305 + r * 0.03, 0.0255, 0.008, 0.026, 0.003, M.shell, { skip: 'y' });
  g.slab(0.33, top + 0.015, 0.36, 0.062, 0.1, 0.028, 0.03, 0.012, M.plate, { flat: true });
  // the computer
  g.box(-0.72, top + 0.225, 0.04, 0.2, 0.45, 0.44, 0.014, M.shell);
  g.box(-0.72, top + 0.225, 0.262, 0.17, 0.42, 0.008, 0.003, M.grille, { skip: 'z' });
  g.box(-0.655, top + 0.225, 0.268, 0.008, 0.36, 0.004, 0.001, M.bar, { uv: [0, 1.05] });
  return g.build();
}

export const BIG = { w: 4.4, h: 4.4 * (540 / 960), y: 1.78 };
/** The frame of the big screen: a thin slab on two feet. */
export function bigScreen() {
  const g = new Geo(), { w, h, y } = BIG;
  g.slab(0, y, -0.045, w + 0.09, h + 0.09, 0.08, 0.05, 0.014, M.plate, { face: M.black });
  for (const x of [-1.2, 1.2]) {
    g.box(x, (y - h / 2) / 2 + 0.02, -0.07, 0.1, y - h / 2 + 0.1, 0.05, 0.01, M.frame);
    g.slab(x, 0.018, -0.02, 0.24, 1.0, 0.036, 0.04, 0.01, M.frame, { flat: true });
  }
  g.box(0, y - h / 2 - 0.056, 0.0, w * 0.5, 0.006, 0.006, 0.002, M.glow);
  return g.build();
}

// ---------------------------------------------------------------- the release module and what docks into it
export const MODULE = { w: 2.5, h: 1.04, d: 0.62, y: 0.6, label: { w: 1.82, h: 0.52, y: 0.845 }, socket: { y: 0.335, r: 0.15, x: [-0.81, -0.27, 0.27, 0.81] }, top: 1.12, face: 0.33 };
const socket = (g: Geo, x: number, y: number, z: number, r: number, i: number) => {
  g.part = i;
  g.facing(x, y, z, () => {
    g.lathe(0, 0, [[r * 1.24, -0.004], [r * 1.24, 0.012], [r * 1.2, 0.018], [r * 1.1, 0.018], [r * 1.07, 0.012], [r * 1.07, -0.02]], M.bright, 56);
    g.lathe(0, 0, [[r * 1.07, -0.012], [r * 0.93, -0.012]], { c: lin('#0a0f18'), r: 0.4, m: 0, e: LIT.socket }, 56);
    g.lathe(0, 0, [[r * 0.93, -0.012], [r * 0.93, -0.06], [r * 0.3, -0.062], [0.0001, -0.062]], M.black, 56);
  });
};
/** A release as a thing: a machined block with its label on the front and a socket for each installation's evidence. */
export function releaseModule() {
  const g = new Geo(), { w, h, d, y } = MODULE;
  g.slab(0, y, 0, w, h, d, 0.085, 0.026, M.body, { seg: 9 });
  g.slab(0, y, d / 2 + 0.002, w - 0.14, h - 0.14, 0.02, 0.055, 0.006, M.plate, { seg: 8 });
  g.slab(0, MODULE.label.y, d / 2 + 0.013, MODULE.label.w + 0.05, MODULE.label.h + 0.05, 0.012, 0.03, 0.004, M.black, { seg: 6 });
  MODULE.socket.x.forEach((x, i) => socket(g, x, MODULE.socket.y, d / 2 + 0.014, MODULE.socket.r, i));
  // the ends: grips; the top: cooling slots and a line of light around the lid
  for (const s of [-1, 1]) {
    g.slab(s * (w / 2 + 0.03), y, 0, 0.05, h * 0.62, d * 0.5, 0.02, 0.012, M.bright);
    g.box(s * (w / 2 + 0.004), y, 0, 0.012, h * 0.74, d * 0.62, 0.004, M.plate);
  }
  g.box(0, y + h / 2 + 0.002, 0, w * 0.8, 0.008, d * 0.56, 0.003, { ...M.plate, p: PAT.none });
  for (let i = 0; i < 27; i++) g.box((i - 13) * 0.068, y + h / 2 + 0.007, 0, 0.034, 0.006, d * 0.46, 0.002, M.dark);
  // feet and the light under it
  for (const x of [-0.95, 0.95]) g.slab(x, 0.04, 0, 0.3, 0.42, 0.08, 0.05, 0.012, M.black, { flat: true });
  g.box(0, 0.078, d / 2 - 0.03, w * 0.86, 0.016, 0.016, 0.004, M.glow);
  g.box(0, 0.078, -d / 2 + 0.03, w * 0.86, 0.016, 0.016, 0.004, M.glow);
  return g.build();
}
export const NODE = { w: 0.92, h: 0.8, d: 0.5, top: 0.86, socket: { y: 0.54, r: 0.15 }, label: { y: 0.215, w: 0.66, h: 0.19 }, face: 0.262 };
/** One installation: a small block with a single socket and its name. */
export function nodeBlock() {
  const g = new Geo(), { w, h, d } = NODE;
  g.slab(0, 0.06 + h / 2, 0, w, h, d, 0.07, 0.022, M.body, { seg: 8 });
  g.slab(0, 0.06 + h / 2, d / 2 + 0.002, w - 0.1, h - 0.1, 0.016, 0.045, 0.005, M.plate, { seg: 7 });
  socket(g, 0, NODE.socket.y, d / 2 + 0.01, NODE.socket.r, 0);
  g.slab(0, NODE.label.y, d / 2 + 0.01, NODE.label.w + 0.03, NODE.label.h + 0.02, 0.01, 0.02, 0.003, M.black);
  g.slab(0, 0.03, 0, w * 0.6, d * 0.7, 0.06, 0.05, 0.012, M.black, { flat: true });
  return g.build();
}
export const SEAL = { r: 0.132, d: 0.075 };
/** A piece of evidence: a puck with a metal rim and a lit face (its icon is a separate mesh). */
export function seal() {
  const g = new Geo(), { r, d } = SEAL;
  g.facing(0, 0, 0, () => {
    g.lathe(0, 0, [[0.0001, -d / 2], [r - 0.012, -d / 2], [r, -d / 2 + 0.012], [r, d / 2 - 0.012], [r - 0.012, d / 2], [r - 0.024, d / 2], [r - 0.028, d / 2 - 0.006]], M.bright, 64);
    g.lathe(0, 0, [[r + 0.0015, -0.007], [r + 0.0015, 0.007]], { c: [1, 1, 1], r: 0.4, m: 0, e: LIT.rim }, 64);
    g.lathe(0, 0, [[r - 0.028, d / 2 - 0.006], [0.0001, d / 2 - 0.006]], M.black, 64);
  });
  return g.build();
}
/** A screen on two slim legs, its middle at height `y`. */
export function panel(w: number, h: number, y: number) {
  const g = new Geo();
  g.slab(0, y, -0.03, w + 0.06, h + 0.06, 0.05, 0.04, 0.012, M.plate, { face: M.black, seg: 8 });
  for (const s of [-1, 1]) {
    g.box(s * w * 0.32, (y - h / 2) / 2, -0.045, 0.05, y - h / 2 + 0.08, 0.03, 0.008, M.frame);
    g.slab(s * w * 0.32, 0.014, -0.02, 0.16, 0.62, 0.028, 0.03, 0.008, M.frame, { flat: true });
  }
  g.box(0, y - h / 2 - 0.036, 0.004, w * 0.4, 0.005, 0.005, 0.0015, M.glow);
  return g.build();
}
export const PLAQUE = { w: 0.98, h: 0.66, d: 0.07 };
export function plaque() {
  const g = new Geo(), { w, h, d } = PLAQUE;
  g.slab(0, 0, 0, w, h, d, 0.09, 0.02, M.body, { face: M.black, seg: 10 });
  g.slab(0, 0, -d / 2 - 0.004, w - 0.16, h - 0.16, 0.012, 0.05, 0.004, M.plate, { seg: 8 });
  g.box(0, -h / 2 + 0.058, d / 2 + 0.002, w * 0.5, 0.008, 0.004, 0.001, { c: [1, 1, 1], r: 0.4, m: 0, e: LIT.bar }, { uv: [0, 0] });
  return g.build();
}
const ZERO = { w: 2.3, h: 3.2, stroke: 0.5, d: 0.72 };
/** The figure zero, as heavy as it looks. */
export function zero() {
  const g = new Geo(), { w, h, stroke, d } = ZERO, a = (w - stroke) / 2, b = (h - stroke * 0.82) / 2, n = 2.7;
  const at = (t: number) => {
    const q = t * Math.PI * 2, c = Math.cos(q), s = Math.sin(q), P = (v: number, k: number) => Math.sign(v) * Math.abs(v) ** (2 / n) * k;
    return [P(c, a), P(s, b)] as const;
  };
  // even steps along the outline, so the bevel is as smooth at the bends as on the sides
  const N = 720, L = [0]; for (let i = 1; i <= N; i++) { const [x0, y0] = at((i - 1) / N), [x1, y1] = at(i / N); L.push(L[i - 1]! + Math.hypot(x1 - x0, y1 - y0)); }
  const even = (t: number) => { const l = (t % 1) * L[N]!; let i = 1; while (i < N && L[i]! < l) i++; return (i - 1 + (l - L[i - 1]!) / (L[i]! - L[i - 1]! || 1)) / N; };
  const line = (inset: number, wide: number) => (t: number) => {
    const u = even(t), [x, y] = at(u), [x0, y0] = at((u + 0.9985) % 1), [x1, y1] = at((u + 0.0015) % 1), tx = x1 - x0, ty = y1 - y0, l = Math.hypot(tx, ty) || 1;
    const nx = ty / l, ny = -tx / l, bar = mix(stroke * 0.82, stroke, Math.abs(nx) ** 1.5), k = inset ? inset - bar / 2 : 0;
    return [x + nx * k, y + h / 2 + ny * k, nx, ny, wide || bar] as const;
  };
  g.loop(line(0, 0), d, 0.05, { c: lin('#8f9bad'), r: 0.26, m: 0.97, p: PAT.brushed }, { seg: 176 });
  // a lit line around the inside, in a groove of its own
  g.loop(line(-0.002, 0.012), 0.16, 0.004, M.black, { seg: 176 });
  g.loop(line(-0.008, 0.012), 0.05, 0.004, { c: [1, 1, 1], r: 0.4, m: 0, e: LIT.run }, { seg: 176, once: true });
  return g.build();
}
const mix = (a: number, b: number, t: number) => a + (b - a) * t;

// ---------------------------------------------------------------- Afi
type P2 = readonly [number, number];
const nums = afiSource.body.match(/-?\d+(\.\d+)?/g)!.map(Number);
const SEGS: P2[][] = [];
for (let i = 2, a: P2 = [nums[0]!, nums[1]!]; i + 5 < nums.length; i += 6) {
  const b: P2 = [nums[i]!, nums[i + 1]!], c: P2 = [nums[i + 2]!, nums[i + 3]!], d: P2 = [nums[i + 4]!, nums[i + 5]!];
  SEGS.push([a, b, c, d]); a = d;
}
const CX = 80, CY = 84, HGT = 96;
/** Afi's body from the canonical outline (assets/mascot/afi.json): its front view
 *  is exactly that silhouette, with a rounded depth. Height 1, standing on y = 0. */
export function afi(rings = 26, n = 112) {
  const dense: [number, number, number][] = [];
  for (const [a, b, c, d] of SEGS) for (let i = 0; i < 240; i++) {
    const t = i / 240, u = 1 - t, f = (k: 0 | 1) => u ** 3 * a![k] + 3 * u * u * t * b![k] + 3 * u * t * t * c![k] + t ** 3 * d![k];
    const x = f(0), y = f(1); dense.push([Math.atan2(y - CY, x - CX), x, y]);
  }
  dense.sort((p, q) => p[0] - q[0]);
  const ring: P2[] = Array.from({ length: n }, (_, k) => {
    const a = -Math.PI + (2 * Math.PI * (k + 0.5)) / n;
    let i = dense.findIndex((p) => p[0] >= a); if (i < 0) i = 0;
    const q = dense[i]!, p = dense[(i + dense.length - 1) % dense.length]!, span = q[0] - p[0], t = span > 0 ? (a - p[0]) / span : 0;
    return [p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t];
  });
  const pos: number[] = [], uv: number[] = [], ix: number[] = [];
  const depth = (t: number, d: number) => d * Math.sqrt(Math.max(0, 1 - t ** 2.4));
  for (const [side, dd] of [[1, 0.3], [-1, 0.24]] as const) {
    const base = pos.length / 3;
    for (let r = 0; r <= rings; r++) {
      const t = Math.sin(((r / rings) * Math.PI) / 2); // finer rings towards the rim, where the body turns
      for (const [x, y] of ring) {
        const sx = CX + (x - CX) * t, sy = CY + (y - CY) * t;
        pos.push((sx - 80) / HGT, (123 - sy) / HGT, side * depth(t, dd)); uv.push(sx / 160, 1 - sy / 160);
      }
    }
    for (let r = 0; r < rings; r++) for (let k = 0; k < n; k++) {
      const a = base + r * n + k, b = base + r * n + ((k + 1) % n), c = a + n, d = b + n;
      if (side > 0) ix.push(a, b, c, b, d, c); else ix.push(a, c, b, b, c, d);
    }
  }
  return { pos, uv, ix, weld: rings * n, n };
}
