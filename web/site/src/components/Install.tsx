// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Three kinds of installation, drawn in the same isometric glass as the rest of
// the page: a tenant in a public cloud, a server at the customer's site and a
// workstation. All three share one form, a dark base with the version slab on
// top, so they read as one family; the kind is the icon etched into the front
// of the base (and the label on the floor). Scenes swap and tint only the
// slab; the base never changes.
import { Cloud, Laptop, Server, type LucideIcon } from 'lucide-react';
import { Cube, type Proj } from './Iso';

export type Kind = 'cloud' | 'server' | 'desk';
export const KINDS: Kind[] = ['cloud', 'server', 'desk'];
export type Box = { x: number; y: number; z: number; w: number; d: number; h: number };

const BASE_H = 0.95;
const ICON: Record<Kind, LucideIcon> = { cloud: Cloud, server: Server, desk: Laptop };

/** The slab that holds the app version. `f` is the footprint. */
export function verBox(_k: Kind, x: number, y: number, f: number): Box {
  return { x, y, z: BASE_H, w: f, d: f, h: 0.42 };
}
/** Top centre of the version slab, where deliveries land and stamps sit. */
export function topOf(p: Proj, b: Box): [number, number] {
  return p.P(b.x + b.w / 2, b.y + b.d / 2, b.z + b.h);
}

/** The base of an installation. Draw it before the slab. */
export function Host({ p, k, x, y, f }: { p: Proj; k: Kind; x: number; y: number; f: number }) {
  const inset = 0.12;
  const b = { x: x + inset, y: y + inset, w: f - 2 * inset, d: f - 2 * inset };
  const K = p.off(0, 0, 1)[1] * -1;
  const size = Math.round(K * BASE_H * 0.6);
  // The icon lies on the front-left face: same shear as the slab labels.
  const [X, Y] = p.P(b.x + 0.3, b.y + b.d, BASE_H / 2 + size / K / 2);
  const Icon = ICON[k];
  return (
    <g className={`ih ih--${k}`}>
      <Cube p={p} b={{ id: `base-${k}`, ...b, z: 0, h: BASE_H, tone: 'dark' }} />
      <g transform={`matrix(0.866,0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`}>
        <Icon x={0} y={0} size={size} strokeWidth={2} className="ih__ico" aria-hidden="true" />
      </g>
      {(() => {
        // a short light strip next to the icon, like the status line on a device
        const a = p.P(b.x + b.w - 0.55, b.y + b.d, BASE_H / 2), c = p.P(b.x + b.w - 0.2, b.y + b.d, BASE_H / 2);
        return <line x1={a[0]} y1={a[1]} x2={c[0]} y2={c[1]} className="ih__strip" />;
      })()}
    </g>
  );
}
