// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Aftory's own views, drawn on canvases that light the screens of the set. The
// data are the illustrative examples from the copy (src/i18n.ts, src/demo), so
// the pictures say the same as the text beside them. A view is redrawn only
// when something on it changes.
import { CanvasTexture, LinearFilter, LinearMipmapLinearFilter, SRGBColorSpace } from 'three';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';

const FONT = "'Inter Variable', Inter, system-ui, sans-serif";
const C = { bg: '#0a1424', head: '#0c1729', line: 'rgba(200,220,255,0.12)', text: '#f2f6fc', muted: '#9fb0ca', accent: '#80b5ff', dim: '#6f819e' };
export const STATE_INK: Record<NodeState, string> = { fixed: '#80b5ff', pending: '#b9cdf0', affected: '#ffffff', stale: '#8c9ab2', unknown: '#7d8ca6', conflict: '#8c9ab2' };
type Ctx = CanvasRenderingContext2D;

export class Screen {
  readonly canvas = document.createElement('canvas');
  readonly tex: CanvasTexture;
  private ctx: Ctx;
  private key = '\0';
  constructor(readonly w: number, readonly h: number, private scale = 2) {
    this.canvas.width = w * scale; this.canvas.height = h * scale;
    this.ctx = this.canvas.getContext('2d')!;
    this.tex = new CanvasTexture(this.canvas);
    this.tex.colorSpace = SRGBColorSpace; this.tex.minFilter = LinearMipmapLinearFilter; this.tex.magFilter = LinearFilter; this.tex.generateMipmaps = true; this.tex.anisotropy = 8;
  }
  /** Draws again only when `key` differs from what is shown. */
  paint(key: string, draw: (x: Ctx) => void) {
    if (key === this.key) return false;
    this.key = key;
    const x = this.ctx;
    x.setTransform(this.scale, 0, 0, this.scale, 0, 0); x.globalAlpha = 1; x.textBaseline = 'alphabetic'; x.textAlign = 'left';
    draw(x);
    this.tex.needsUpdate = true;
    return true;
  }
}

const type = (x: Ctx, size: number, weight = 450, color = C.text, spacing = 0) => { x.font = `${weight} ${size}px ${FONT}`; x.fillStyle = color; if ('letterSpacing' in x) x.letterSpacing = `${spacing}px`; };
const text = (x: Ctx, s: string, px: number, py: number, align: CanvasTextAlign = 'left') => { x.textAlign = align; x.fillText(s, px, py); };
const rule = (x: Ctx, x0: number, y: number, x1: number) => { x.fillStyle = C.line; x.fillRect(x0, y, x1 - x0, 1); };
const box = (x: Ctx, a: number, b: number, w: number, h: number, r: number, fill?: string, stroke?: string) => { x.beginPath(); x.roundRect(a, b, w, h, r); if (fill) { x.fillStyle = fill; x.fill(); } if (stroke) { x.strokeStyle = stroke; x.lineWidth = 1.2; x.stroke(); } };

/** Text no wider than `max`: smaller if it has to be (languages differ in length). */
const fit = (x: Ctx, s: string, max: number, size: number, weight: number, color: string, spacing = 0) => { let k = size; do { type(x, k, weight, color, spacing); k -= 0.5; } while (x.measureText(s).width > max && k > size * 0.6); };
const wrap = (x: Ctx, s: string, max: number) => { const out: string[] = []; let l = ''; for (const w of s.split(' ')) { const n = l ? `${l} ${w}` : w; if (x.measureText(n).width > max && l) { out.push(l); l = w; } else l = n; } if (l) out.push(l); return out; };

/** The state icons of the site (components/Status.tsx), 16 by 16 units. */
export function stateIcon(x: Ctx, s: NodeState, px: number, py: number, size: number, color = STATE_INK[s]) {
  x.save(); x.translate(px, py); x.scale(size / 16, size / 16); x.strokeStyle = color; x.lineWidth = 1.7; x.lineCap = 'round'; x.lineJoin = 'round';
  const p = (d: string) => x.stroke(new Path2D(d)), ring = () => { x.beginPath(); x.arc(8, 8, 6.4, 0, 7); x.stroke(); };
  if (s === 'affected') p('M8 1.5 15 14H1L8 1.5ZM8 6v4M8 11.6v.4');
  else if (s === 'fixed') { ring(); p('m5 8.2 2 2 4-4.3'); }
  else if (s === 'pending') { ring(); p('M8 4.6V8l2.2 1.6'); }
  else if (s === 'stale') p('M4 2h8M4 14h8M5 2c0 3 6 3 6 6s-6 3-6 6M11 2c0 3-6 3-6 6s6 3 6 6');
  else { ring(); p('M6.3 6.2a1.8 1.8 0 1 1 2.5 1.7c-.5.2-.8.6-.8 1.1v.3M8 11.4v.4'); }
  x.restore();
}

function header(x: Ctx, w: number, h: number, crumb: string, right?: string, size = 15) {
  x.fillStyle = C.head; x.fillRect(0, 0, w, h); rule(x, 0, h - 1, w);
  x.fillStyle = C.accent; x.beginPath(); x.arc(28, h / 2, 4.5, 0, 7); x.fill();
  type(x, size, 500, C.muted); text(x, crumb, 44, h / 2 + size * 0.36);
  if (right) { type(x, size - 1, 500, C.muted); const m = x.measureText(right).width; box(x, w - 24 - m - 20, h / 2 - 13, m + 20, 26, 13, undefined, 'rgba(200,220,255,0.24)'); type(x, size - 1, 500, C.muted); text(x, right, w - 34 - m, h / 2 + size * 0.34); }
}

export interface ConsoleRow { state: NodeState; version: string; flash: number }
export const CONSOLE = { w: 960, h: 540 };
/** The installed base of release 4.2.1: the big screen over the hall. */
export function consoleView(s: Screen, t: Copy, day: number, rows: ConsoleRow[], quiet = 0) {
  const d = t.days, ok = rows.filter((r) => r.state === 'fixed').length, { w, h } = CONSOLE;
  const q = Math.round(quiet * 24) / 24;
  s.paint(`${day}|${rows.map((r) => `${r.state}${r.version}${Math.round(r.flash * 12)}`).join()}|${q}`, (x) => {
    x.fillStyle = C.bg; x.fillRect(0, 0, w, h);
    x.globalAlpha = 1 - q;
    header(x, w, 58, `${t.features.chapters[2]!.tag} / 4.2.1`, undefined, 17);
    type(x, 17, 500, C.muted); const dw = 26 + (day > 9 ? 12 : 0);
    text(x, d.day, w - 34 - dw, 35, 'right'); type(x, 23, 700); text(x, String(day), w - 32, 37, 'right');
    type(x, 16, 550, C.muted, 1.4); text(x, t.features.release.title.toUpperCase(), 34, 120); const rw = x.measureText(t.features.release.title.toUpperCase()).width;
    type(x, 64, 780, C.text, -3); text(x, '4.2.1', 34 + rw + 20, 128);
    rows.forEach((r, i) => {
      const y = 162 + i * 92, ink = STATE_INK[r.state];
      rule(x, 34, y, w - 34);
      if (r.flash > 0) { x.save(); x.globalAlpha = (1 - q) * r.flash * 0.34; x.fillStyle = r.state === 'fixed' ? '#2968e8' : '#6f86ad'; x.fillRect(18, y + 5, w - 36, 82); x.restore(); }
      type(x, 27, 640); text(x, d.nodes[i]!, 34, y + 56);
      type(x, 23, 450, C.muted); text(x, r.version, 400, y + 56);
      stateIcon(x, r.state, 588, y + 33, 28, ink);
      fit(x, d.stamp[r.state]!, 300, 27, 600, ink); text(x, d.stamp[r.state]!, 630, y + 56);
    });
    rule(x, 0, 446, w); x.fillStyle = C.head; x.fillRect(0, 447, w, h - 447);
    const foot = (a: string, b: string, px: number) => { type(x, 21, 450, C.muted); text(x, a, px, 503); const m = x.measureText(a).width; type(x, 31, 720); text(x, b, px + m + 16, 506); return px + m + 16 + x.measureText(b).width; };
    const e = foot(t.journey.pub[0]!, day >= 2 ? '3/3' : '0/3', 34);
    foot(t.journey.conf[0]!, `${ok}/3`, e + 56);
  });
}

export const RELEASE = { w: 800, h: 480 };
/** One build of release 4.2.1; `scan` 0..1 uncovers its digest from the left. */
export function releaseView(s: Screen, t: Copy, i: 0 | 1, scan: number, differs: number) {
  const r = t.features.release, [build, digest] = t.features.builds[i]!, [other, digest2] = t.features.builds[(1 - i) as 0 | 1]!, { w, h } = RELEASE;
  const k = Math.round(scan * 40), q = Math.round(differs * 12) / 12;
  s.paint(`${k}|${q}`, (x) => {
    x.fillStyle = C.bg; x.fillRect(0, 0, w, h);
    header(x, w, 56, `${r.app} / 4.2.1`, r.immutable, 17);
    type(x, 16, 550, C.muted, 1.4); text(x, r.title.toUpperCase(), 32, 102);
    type(x, 84, 780, C.text, -4); text(x, '4.2.1', 28, 182);
    type(x, 28, 500); text(x, build, 32, 226);
    rule(x, 32, 256, w - 32);
    type(x, 17, 450, C.muted); text(x, r.digest, 32, 290); text(x, r.sbom, 520, 290);
    fit(x, r.sbomV, w - 552, 21, 550, C.text); text(x, r.sbomV, 520, 321);
    // the digest settles character by character; where the other build differs, it stands out
    const n = digest.length, done = (k / 40) * (n + 6), p0 = 'sha256:'.length; let px = 32;
    for (let c = 0; c < n; c++) {
      const known = c < done - 6 || c < p0, near = c < done, ch = known ? digest[c]! : near ? '0123456789abcdef'[(c * 7 + k * 5) % 16]! : '·';
      const mark = q > 0 && c >= p0 && digest[c] !== digest2[c];
      type(x, 23, mark ? 700 : 520, known ? (mark && q > 0.5 ? C.accent : C.text) : C.dim);
      text(x, ch, px + 7, 323, 'center'); px += c < p0 ? x.measureText(ch).width + 1.5 : 14.6;
    }
    x.globalAlpha = q; x.translate(0, (1 - q) * 14);
    box(x, 32, 356, w - 64, 88, 12, '#0c1a30', 'rgba(128,181,255,0.42)');
    type(x, 42, 300, C.accent); text(x, '≠', 56, 414);
    type(x, 17, 450, C.muted); text(x, `${r.compare} ${other}`, 104, 391); type(x, 22, 640); text(x, r.differs, 104, 421);
  });
}

export const RECORD = { w: 800, h: 500 };
/** A record of evidence; its rows are written as the evidence arrives. */
export function recordView(s: Screen, t: Copy, shown: number) {
  const r = t.features.record, { w, h } = RECORD, k = Math.round(shown * r.rows.length * 10) / 10;
  s.paint(String(k), (x) => {
    x.fillStyle = C.bg; x.fillRect(0, 0, w, h);
    header(x, w, 56, `${t.features.chapters[1]!.tag} / EV-20931`, r.valid, 17);
    type(x, 32, 720, C.text, -0.6); text(x, r.title, 32, 112);
    r.rows.forEach(([a, b], i) => {
      const y = 140 + i * (332 / r.rows.length), on = Math.min(1, Math.max(0, k - i)), last = i === r.rows.length - 1, mid = y + 332 / r.rows.length / 2 + 7;
      rule(x, 32, y, w - 32);
      x.globalAlpha = 0.35 + 0.65 * on; type(x, 19, 450, C.muted); text(x, a, 32, mid);
      x.globalAlpha = on;
      if (last) stateIcon(x, 'fixed', 238, mid - 18, 23);
      fit(x, b, w - 300, 21, last ? 680 : 520, last ? C.accent : C.text); text(x, b, last ? 270 : 238, mid);
      x.globalAlpha = 1;
    });
  });
}

export const TREE = { w: 800, h: 500 };
/** One customer's installation, node by node; `lit` counts the nodes that have reported. */
export function treeView(s: Screen, t: Copy, lit: number) {
  const tr = t.features.tree, { w, h } = TREE, k = Math.round(lit * 10) / 10;
  s.paint(String(k), (x) => {
    x.fillStyle = C.bg; x.fillRect(0, 0, w, h);
    header(x, w, 56, `${t.features.chapters[2]!.tag} / ${tr.customer}`, tr.scope, 17);
    type(x, 32, 720, C.text, -0.6); text(x, tr.customer, 32, 114); const m = x.measureText(tr.customer).width; type(x, 26, 450, C.muted); text(x, `/ ${tr.install}`, 32 + m + 12, 114);
    tr.nodes.forEach(([n, st, why], i) => {
      const y = 148 + i * 84, on = Math.min(1, Math.max(0, k - i)), s0 = (on > 0.5 ? st : 'unknown') as NodeState, ink = STATE_INK[s0];
      rule(x, 32, y, w - 32);
      if (on > 0 && on < 1) { x.globalAlpha = Math.sin(on * Math.PI) * 0.4; x.fillStyle = '#2968e8'; x.fillRect(20, y + 4, w - 40, 76); x.globalAlpha = 1; }
      stateIcon(x, s0, 34, y + 30, 25, ink); type(x, 25, 640); text(x, n, 74, y + 51);
      fit(x, t.days.stamp[s0]!, 180, 23, 600, ink); text(x, t.days.stamp[s0]!, 252, y + 51);
      type(x, 19, 450, C.muted); if (on > 0.5) { const l = wrap(x, why, w - 486).slice(0, 2); l.forEach((q, j) => text(x, q, 454, y + (l.length > 1 ? 38 + j * 25 : 50))); }
    });
  });
}

export const CAMPAIGN = { w: 560, h: 700 };
/** A campaign that cannot be closed while one installation is unknown. */
export function campaignView(s: Screen, t: Copy, done: number, shake: number) {
  const c = t.features.campaign, { w, h } = CAMPAIGN, k = Math.round(done * 20) / 20, q = Math.round(shake * 8) / 8;
  s.paint(`${k}|${q}`, (x) => {
    x.fillStyle = C.bg; x.fillRect(0, 0, w, h);
    header(x, w, 56, c.id, undefined, 18);
    type(x, 31, 720, C.text, -0.6); wrap(x, c.title, w - 64).slice(0, 2).forEach((l, i) => text(x, l, 32, 108 + i * 38));
    box(x, 32, 164, w - 64, 10, 5, 'rgba(200,220,255,0.12)'); box(x, 32, 164, Math.max(10, ((w - 64) * k) / c.items.length), 10, 5, '#3b78f0');
    type(x, 19, 480, C.muted); text(x, c.progress(Math.floor(k + 0.02)), 32, 206);
    c.items.forEach(([n, st, why], i) => {
      const y = 232 + i * 74, on = k >= i + 0.98, s0 = (on ? st : 'unknown') as NodeState;
      rule(x, 32, y, w - 32); stateIcon(x, s0, 34, y + 25, 25); type(x, 23, 640); text(x, n, 76, y + 34); fit(x, why, w - 120, 18, 450, C.muted); if (on || i === 3) text(x, why, 76, y + 59);
    });
    const y = 548, sh = Math.sin(q * 25) * q * 7;
    box(x, 32 + sh, y, w - 64, 54, 12, '#111d31', 'rgba(200,220,255,0.18)'); type(x, 20, 600, C.dim); text(x, c.close, w / 2 + sh, y + 34, 'center');
    type(x, 19, 640, C.text); text(x, c.lock[0]!, 32, y + 88); type(x, 18, 450, C.muted); wrap(x, c.lock[1]!, w - 64).slice(0, 2).forEach((l, i) => text(x, l, 32, y + 114 + i * 23));
  });
}

export const LABEL = { w: 700, h: 200 };
/** The plate on a release module: version, build and digest. */
export function labelView(s: Screen, t: Copy, i: 0 | 1, shown: number, name?: string) {
  const [build, digest] = t.features.builds[i]!, { w, h } = LABEL, k = Math.round(shown * 24) / 24;
  s.paint(`${k}|${name ?? ''}`, (x) => {
    x.fillStyle = '#04070c'; x.fillRect(0, 0, w, h);
    if (name) { type(x, 92, 760, '#e8eefa', -3); text(x, name, w / 2, 132, 'center'); return; }
    type(x, 19, 560, '#8fa2c0', 2.4); text(x, t.features.release.title.toUpperCase(), 32, 50);
    type(x, 128, 800, '#eef3fc', -7); text(x, '4.2.1', 24, 164);
    x.globalAlpha = k; x.beginPath(); x.save(); x.rect(0, 0, w * k + 1, h); x.clip();
    type(x, 27, 560, '#dfe8f8'); text(x, build, w - 32, 98, 'right'); type(x, 25, 480, '#80b5ff'); text(x, digest, w - 32, 142, 'right');
    x.restore();
  });
}

/** The workstation's own screen: which version it runs and what is known about it. */
export function deskView(s: Screen, t: Copy, r: { state: NodeState; version: string }) {
  s.paint(`${r.state}|${r.version}`, (x) => {
    const { w, h } = s, ink = STATE_INK[r.state];
    x.fillStyle = C.bg; x.fillRect(0, 0, w, h);
    header(x, w, 46, t.days.nodes[2]!, undefined, 17);
    type(x, 88, 780, C.text, -4); text(x, r.version, 30, 158);
    stateIcon(x, r.state, 34, 206, 36, ink); type(x, 32, 620, ink); text(x, t.days.stamp[r.state]!, 86, 236);
  });
}

export const FACE = { w: 640, h: 432 };
const ICONS = [
  'M6 2h9l5 5v15H4V4a2 2 0 0 1 2-2ZM14 2v6h6M10 12a1.5 1.5 0 0 0-1.5 1.5v1a1 1 0 0 1-1 1 1 1 0 0 1 1 1v1A1.5 1.5 0 0 0 10 19M14 12a1.5 1.5 0 0 1 1.5 1.5v1a1 1 0 0 0 1 1 1 1 0 0 0-1 1v1A1.5 1.5 0 0 1 14 19',
  'M12 2a10 10 0 1 0 10 10M12 7a5 5 0 1 0 5 5M12 12 20 4M12 12h.01',
  'M3 3h7v7H3zM14 14h7v7h-7zM6.500 10v4a3.500 3.500 0 0 0 3.500 3.500h4',
  'M7 7h10v10H7zM10 10h4v4h-4zM9 2v5M15 2v5M9 17v5M15 17v5M2 9h5M2 15h5M17 9h5M17 15h5',
  'M3 4h18v16H3zM3 9.500h18M3 14.800h18M9 9.500V20M15 9.500V20',
  'M4 12h11M11 7.500l4.500 4.500L11 16.500M14 3h4a3 3 0 0 1 3 3v12a3 3 0 0 1-3 3h-4',
];
/** The face of a plaque: what Aftory takes data from. */
export function plaqueView(s: Screen, i: number, name: string) {
  s.paint(name, (x) => {
    const { w, h } = FACE;
    x.fillStyle = '#060a12'; x.fillRect(0, 0, w, h);
    x.save(); x.translate(w / 2 - 62, 74); x.scale(124 / 24, 124 / 24); x.strokeStyle = C.accent; x.lineWidth = 1.5; x.lineCap = 'round'; x.lineJoin = 'round'; x.stroke(new Path2D(ICONS[i % ICONS.length]!)); x.restore();
    type(x, 54, 650, C.text, -1); let l = wrap(x, name, w - 70); if (l.length > 2) { type(x, 46, 650, C.text, -1); l = wrap(x, name, w - 50); }
    l.forEach((q, j) => text(x, q, w / 2, (l.length > 1 ? 282 : 306) + j * 60, 'center'));
  });
}
export const MARK = 256;
/** The sign on a seal: its state. */
export function markView(s: Screen, state: NodeState) {
  s.paint(state, (x) => { x.clearRect(0, 0, MARK, MARK); x.fillStyle = 'rgba(8,14,26,1)'; x.fillRect(0, 0, MARK, MARK); stateIcon(x, state, 48, 48, 160, state === 'fixed' ? '#9cc6ff' : state === 'stale' ? '#a9b7cf' : '#ffffff'); });
}
