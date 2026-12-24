// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Camera work. A shot says what must be seen and from which side; the distance
// and the framing follow from the window, so the same place on the page shows
// the same thing on a phone and on an ultrawide screen. Between shots every
// value runs along one smooth curve that never overshoots: the camera eases
// through the shots without stopping at each of them.

export type V3 = readonly [number, number, number];
export interface Shot {
  /** place on the timeline */
  u: number;
  /** the point looked at */
  at: V3;
  /** the side it is seen from: degrees to the right of the front, degrees above the floor */
  az: number; el: number;
  /** what has to fit, in metres across and up at that point */
  w: number; h: number;
  fov?: number;
  /** where the text is: a column on the left (or 'right'), which in a portrait window goes below the picture
   *  or above it ('top'); or in every window above it ('over') or both above and below ('between') */
  text?: boolean | 'right' | 'top' | 'over' | 'between';
  /** the part of the window to use instead of the usual one */
  rect?: Rect;
  /** depth of field, 0 sharp everywhere to 1 shallow */
  blur?: number;
  /** focus nearer (−) or further (+) than the point looked at, metres */
  focus?: number;
  /** differences in a portrait window */
  tall?: Partial<Omit<Shot, 'u' | 'tall'>>;
}
/** The part of the window a shot may use, 0..1 from the top left. */
export type Rect = readonly [number, number, number, number];

export interface View { at: [number, number, number]; az: number; el: number; d: number; fov: number; sx: number; sy: number; blur: number; focus: number }
const FIELDS = ['x', 'y', 'z', 'az', 'el', 'ld', 'fov', 'sx', 'sy', 'blur', 'focus'] as const;
type Row = Record<(typeof FIELDS)[number], number>;

/** Text below the picture instead of beside it: the same line as the (max-aspect-ratio: 20/21) rules in stage.css. */
export const isTall = (w: number, h: number) => h >= w * 1.05;

/** How far the text beside a picture reaches, in pixels: the same sum as --edge and --copy-w in styles.css. */
export function column(w: number, h: number) {
  const s = Math.min(w, h * 2.39), u = Math.min(s / 100, h * 0.0178);
  return Math.max(20, (w - s) / 2 + s * 0.06) + Math.min(Math.max(300, Math.min(960, u * 31)), w * 0.36);
}

/** The window a shot is framed for; the text's own size decides how much of it is left for the picture. */
export interface Win {
  w: number; h: number;
  /** pixels of the height that a phone's own bars leave visible */
  seen?: number;
  /** pixels from the top: where the text above the picture ends and where the text below it starts */
  high?: number; low?: number;
  /** pixels that a column of text beside the picture takes, from the edge it stands at */
  beside?: number;
}
const within = (x: number, a: number, b: number) => Math.min(b, Math.max(a, x));

/** The free part of the window for a shot. */
export function room({ w, h, seen = h, high, low, beside = column(w, h) }: Win, text: Shot['text']): Rect {
  if (text === 'between') return [0.04, within((high ?? h * 0.27) / h + 0.02, 0.2, 0.5), 0.96, within((low ?? h * 0.87) / h - 0.02, 0.6, 0.95)];
  if (text === 'over') return [0.03, within((high ?? h * 0.36) / h + 0.02, 0.2, 0.6), 0.97, (seen / h) * 0.96];
  if (isTall(w, h)) {
    if (text === 'top') return [0.02, within(((high ?? 490) + 10) / h, 0.4, 0.8), 0.98, (seen / h) * 0.97];
    return [0.03, 84 / h, 0.97, text ? within(((low ?? seen - 318) - 26) / h, 0.34, 0.7) : (seen / h) * 0.95];
  }
  const top = Math.min(0.16, 84 / h);
  if (!text) return [0.03, top, 0.97, 0.96];
  const side = within((beside + 16) / w, 0.36, 0.5);
  return text === 'right' ? [0.015, top, 1 - side, 0.95] : [side, top, 0.985, 0.95];
}

/** Distance and framing for one shot in a window. */
export function frame(s: Shot, win: Win): Row {
  const { w, h } = win;
  const m = isTall(w, h) && s.tall ? { ...s, ...s.tall } : s;
  // in a portrait window the wide side is the upright one, so the lens opens that way
  const [x0, y0, x1, y1] = m.rect ?? room(win, m.text), lens = Math.tan(((m.fov ?? 30) * Math.PI) / 360) * (isTall(w, h) ? 1.55 : 1), fov = (Math.atan(lens) * 360) / Math.PI, ty = lens, tx = (ty * w) / h;
  const d = Math.max(m.w / (2 * tx * (x1 - x0)), m.h / (2 * ty * (y1 - y0)));
  // the point looked at sits in the middle of the free part: the lens is shifted, the picture is not turned
  return { x: m.at[0], y: m.at[1], z: m.at[2], az: m.az, el: m.el, ld: Math.log(d), fov, sx: -(x0 + x1 - 1), sy: y0 + y1 - 1, blur: m.blur ?? 0.35, focus: m.focus ?? 0 };
}

/** Monotone cubic (Fritsch–Carlson) through the rows at `us`. */
export function curve(us: readonly number[], rows: readonly Row[]) {
  const n = us.length, tan: Row[] = rows.map(() => ({}) as Row);
  for (const f of FIELDS) {
    const dl: number[] = [];
    for (let i = 0; i < n - 1; i++) dl.push((rows[i + 1]![f] - rows[i]![f]) / (us[i + 1]! - us[i]! || 1));
    for (let i = 0; i < n; i++) {
      const a = dl[i - 1], b = dl[i];
      if (a === undefined || b === undefined || a * b <= 0) { tan[i]![f] = 0; continue; }
      const h0 = us[i]! - us[i - 1]!, h1 = us[i + 1]! - us[i]!, w1 = 2 * h1 + h0, w2 = h1 + 2 * h0;
      tan[i]![f] = (w1 + w2) / (w1 / a + w2 / b);
    }
  }
  return (u: number): View => {
    let i = 0;
    while (i < n - 2 && u > us[i + 1]!) i++;
    const a = rows[i]!, b = rows[Math.min(n - 1, i + 1)]!, h = us[Math.min(n - 1, i + 1)]! - us[i]! || 1, t = Math.min(1, Math.max(0, (u - us[i]!) / h));
    const t2 = t * t, t3 = t2 * t, h00 = 2 * t3 - 3 * t2 + 1, h10 = t3 - 2 * t2 + t, h01 = -2 * t3 + 3 * t2, h11 = t3 - t2;
    const v = (f: (typeof FIELDS)[number]) => h00 * a[f] + h10 * h * tan[i]![f] + h01 * b[f] + h11 * h * tan[Math.min(n - 1, i + 1)]![f];
    return { at: [v('x'), v('y'), v('z')], az: v('az'), el: v('el'), d: Math.exp(v('ld')), fov: v('fov'), sx: v('sx'), sy: v('sy'), blur: v('blur'), focus: v('focus') };
  };
}

export function track(shots: readonly Shot[], win: Win) {
  return curve(shots.map((s) => s.u), shots.map((s) => frame(s, win)));
}

export const clamp01 = (x: number) => Math.min(1, Math.max(0, x));
/** progress of x through [a, b] */
export const seg = (x: number, a: number, b: number) => clamp01((x - a) / (b - a));
export const smooth = (x: number) => { const t = clamp01(x); return t * t * (3 - 2 * t); };
export const mix = (a: number, b: number, t: number) => a + (b - a) * t;
