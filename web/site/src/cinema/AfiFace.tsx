// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi's face, drawn live on the rendered 3D body. Blender exports three
// projected points of the body's front surface per frame (face centre, a point
// 20 svg units to the right, one 20 units up); from them we build the affine
// map from the canonical face (assets/mascot, 160 x 160 units) to frame pixels.
// The eyes look at a target point with a small spring; faces are the official
// set from AfiFigure. Afi reacts to time and events only, never to a state.
import { forwardRef, useImperativeHandle, useRef } from 'react';
import { AfiFaces } from '../components/AfiFigure';

export type FaceName = 'idle' | 'sleep' | 'happy' | 'focus' | 'shock' | 'wink' | 'sad' | 'sus';
export interface FaceAnchors { face: number[][] }
export interface AfiFaceApi {
  /** Place the face from normalised anchors (frame size fw x fh). */
  place(a: number[][], fw: number, fh: number): void;
  face(f: FaceName): void;
  /** Look at a point in frame pixels (null: straight ahead). */
  look(p: [number, number] | null): void;
  blink(): void;
}

const AfiFace = forwardRef<AfiFaceApi>(function AfiFace(_, ref) {
  const g = useRef<SVGGElement | null>(null);
  const eyes = useRef<SVGGElement | null>(null);
  const lid = useRef<SVGGElement | null>(null);
  const st = useRef({ m: [1, 0, 0, 1, 0, 0], tx: 0, ty: 0, x: 0, y: 0, vx: 0, vy: 0, raf: 0, last: 0 });

  useImperativeHandle(ref, () => {
    const s = st.current;
    const step = (now: number) => {
      const dt = Math.min(0.05, (now - (s.last || now)) / 1000);
      s.last = now;
      // critically damped-ish spring, ~250 ms settle
      const k = 120, c = 20;
      s.vx += ((s.tx - s.x) * k - s.vx * c) * dt;
      s.vy += ((s.ty - s.y) * k - s.vy * c) * dt;
      s.x += s.vx * dt;
      s.y += s.vy * dt;
      eyes.current?.setAttribute('transform', `translate(${s.x.toFixed(2)} ${s.y.toFixed(2)})`);
      if (Math.abs(s.tx - s.x) + Math.abs(s.ty - s.y) + Math.abs(s.vx) + Math.abs(s.vy) > 0.02) s.raf = requestAnimationFrame(step);
      else { s.raf = 0; s.last = 0; }
    };
    const kick = () => { if (!s.raf) s.raf = requestAnimationFrame(step); };
    return {
      place(a, fw, fh) {
        const P = (i: number): [number, number] => [a[i]![0]! * fw, a[i]![1]! * fh];
        const [c0, c1] = P(0), [x0, x1] = P(1), [y0, y1] = P(2);
        const ax = (x0 - c0) / 20, bx = (x1 - c1) / 20;
        const cy = -(y0 - c0) / 20, dy = -(y1 - c1) / 20;
        const e = c0 - 80 * ax - 82.5 * cy, f = c1 - 80 * bx - 82.5 * dy;
        s.m = [ax, bx, cy, dy, e, f];
        g.current?.setAttribute('transform', `matrix(${s.m.map((v) => v.toFixed(3)).join(' ')})`);
      },
      face(f) { g.current?.setAttribute('data-face', f); },
      look(p) {
        if (!p) { s.tx = 0; s.ty = 0; kick(); return; }
        // screen offset from the face centre, mapped back into face units
        const [a, b, c, d, e, f] = s.m as [number, number, number, number, number, number];
        const cx = a * 80 + c * 82.5 + e, cyy = b * 80 + d * 82.5 + f;
        const dx = p[0] - cx, dyy = p[1] - cyy;
        const det = a * d - b * c || 1;
        let u = (d * dx - c * dyy) / det, v = (-b * dx + a * dyy) / det;
        const len = Math.hypot(u, v) || 1;
        const r = Math.min(1, len / 160) * 4.5; // at most 4.5 units of the 160 box
        u = (u / len) * r; v = (v / len) * r * 0.7;
        s.tx = u; s.ty = v; kick();
      },
      blink() {
        lid.current?.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(0.12)', offset: 0.5 }, { transform: 'scaleY(1)' }], { duration: 170 });
      },
    };
  }, []);

  return (
    <g ref={g} className="afi-face" data-face="sleep">
      <g ref={lid} className="afi-face__lid"><g ref={eyes}>
        <AfiFaces prefix="ff" />
      </g></g>
    </g>
  );
});
export default AfiFace;
