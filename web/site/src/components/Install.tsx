// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Three kinds of installation, drawn in the same isometric glass as the rest of
// the page: a tenant in a public cloud, a rack at the customer's site and a
// workstation. Each one carries the app version in one "version box" (a slab on
// the cloud and the rack, the screen on the workstation). Scenes swap and tint
// only that box; the host around it never changes.
import { Cube, faces, type Proj } from './Iso';

export type Kind = 'cloud' | 'server' | 'desk';
export const KINDS: Kind[] = ['cloud', 'server', 'desk'];
export type Box = { x: number; y: number; z: number; w: number; d: number; h: number };

/** The part of an installation that holds the app version. `f` is the footprint. */
export function verBox(k: Kind, x: number, y: number, f: number): Box {
  if (k === 'desk') return { x: x + 0.08, y, z: 0.08, w: f - 0.16, d: 0.12, h: 1.25 };
  if (k === 'server') return { x, y, z: 1.02, w: f, d: f, h: 0.4 };
  return { x, y, z: 0.5, w: f, d: f, h: 0.4 };
}
/** Top centre of the version box, where deliveries land and stamps sit. */
export function topOf(p: Proj, b: Box): [number, number] {
  return p.P(b.x + b.w / 2, b.y + b.d / 2, b.z + b.h);
}

// A cloud outline, 1 unit wide, centred on its base line.
const CLOUD = 'M-0.36 0 H0.36 A0.15 0.15 0 0 0 0.41 -0.28 A0.22 0.22 0 0 0 0.03 -0.43 A0.18 0.18 0 0 0 -0.3 -0.27 A0.14 0.14 0 0 0 -0.36 0 Z';

/** Everything of an installation except its version box. Draw it before the box. */
export function Host({ p, k, x, y, f }: { p: Proj; k: Kind; x: number; y: number; f: number }) {
  const { P } = p;
  if (k === 'cloud') {
    // A cloud standing behind a plinth: the tenant lives "in" a provider's region.
    const [cx, cy] = P(x + f / 2, y + f / 2, 0.9);
    const W = 2 * f * p.C * 1.04;
    return (
      <g className="ih ih--cloud">
        <g transform={`translate(${(cx + W * 0.11).toFixed(1)} ${(cy - W * 0.02).toFixed(1)}) scale(${W.toFixed(1)})`}>
          <path d={CLOUD} className="ih__cloud-back" vectorEffect="non-scaling-stroke" />
        </g>
        <g transform={`translate(${(cx + W * 0.08).toFixed(1)} ${(cy - W * 0.05).toFixed(1)}) scale(${W.toFixed(1)})`}>
          <path d={CLOUD} className="ih__cloud" vectorEffect="non-scaling-stroke" />
        </g>
        <Cube p={p} b={{ id: 'cp', x: x + 0.12, y: y + 0.12, z: 0, w: f - 0.24, d: f - 0.24, h: 0.48, tone: 'dark' }} />
      </g>
    );
  }
  if (k === 'server') {
    // A rack of three units with status lights and vents.
    const u = { x: x + 0.14, y: y + 0.14, w: f - 0.28, d: f - 0.28 };
    return (
      <g className="ih ih--server">
        {[0, 1, 2].map((n) => {
          const z = n * 0.34, y1 = u.y + u.d, mid = z + 0.15;
          const a = P(u.x + 0.22, y1, mid), b = P(u.x + 0.95, y1, mid), led = P(u.x + u.w - 0.25, y1, mid);
          return (
            <g key={n}>
              <Cube p={p} b={{ id: `u${n}`, ...u, z, h: 0.3, tone: 'dark' }} />
              <line x1={a[0]} y1={a[1]} x2={b[0]} y2={b[1]} className="ih__vent" />
              <circle cx={led[0]} cy={led[1]} r={p.C * 0.05} className={n === 2 ? 'ih__led ih__led--on' : 'ih__led'} />
            </g>
          );
        })}
      </g>
    );
  }
  // Workstation: a laptop base with a keyboard field; the screen is the version box.
  const kb = faces(p, { x: x + 0.22, y: y + 0.42, z: 0.08, w: f - 0.44, d: 0.82, h: 0 });
  const pad = faces(p, { x: x + 0.7, y: y + 1.36, z: 0.08, w: 0.5, d: 0.34, h: 0 });
  return (
    <g className="ih ih--desk">
      <Cube p={p} b={{ id: 'kb', x, y, z: 0, w: f, d: f, h: 0.08, tone: 'dark' }} />
      <polygon points={kb.top} className="ih__keys" />
      <polygon points={pad.top} className="ih__keys" />
    </g>
  );
}
