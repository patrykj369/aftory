// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Isometric glass slabs drawn as SVG polygons. A slab is a library, a build or
// a version inside one installation. Faces are translucent "ice" with a thin
// bright edge; the tone only tints the glass, the state is always also text.
// Motion is done on the <g> groups (transform, opacity), never on the points.
import type { CSSProperties, ReactNode } from 'react';

export type Tone = 'glass' | 'dark' | 'lime' | 'fixed' | 'pending' | 'affected' | 'stale' | 'unknown';
export type Block = { id: string; x: number; y: number; z: number; w: number; d: number; h: number; label?: string; side?: 'l' | 'r'; tone: Tone };
export type Pt = [number, number];

export function projector(S: number, K: number, OX: number, OY: number) {
  const C = S * 0.866, SN = S * 0.5;
  const P = (x: number, y: number, z: number): Pt => [OX + (x - y) * C, OY + (x + y) * SN - z * K];
  /** Screen offset (px in viewBox units) for moving by (dx, dy, dz) grid units. */
  const off = (dx: number, dy: number, dz = 0): Pt => [(dx - dy) * C, (dx + dy) * SN - dz * K];
  const shift = (dx: number, dy: number, dz = 0) => { const [x, y] = off(dx, dy, dz); return `translate(${x.toFixed(1)}px, ${y.toFixed(1)}px)`; };
  return { P, C, SN, off, shift };
}
export type Proj = ReturnType<typeof projector>;

export const pts = (a: Pt[]) => a.map((p) => `${p[0].toFixed(1)},${p[1].toFixed(1)}`).join(' ');

/** The three visible faces of a box, as point strings. */
export function faces(p: Proj, b: Pick<Block, 'x' | 'y' | 'z' | 'w' | 'd' | 'h'>) {
  const { P } = p;
  const x1 = b.x + b.w, y1 = b.y + b.d, z1 = b.z + b.h;
  return {
    top: pts([P(b.x, b.y, z1), P(x1, b.y, z1), P(x1, y1, z1), P(b.x, y1, z1)]),
    left: pts([P(b.x, y1, z1), P(x1, y1, z1), P(x1, y1, b.z), P(b.x, y1, b.z)]),
    right: pts([P(x1, b.y, z1), P(x1, y1, z1), P(x1, y1, b.z), P(x1, b.y, b.z)]),
    // the front vertical edge and the top rim, drawn brighter like the edge of a glass plate
    rim: pts([P(b.x, y1, z1), P(x1, y1, z1), P(x1, b.y, z1)]),
    edge: [P(x1, y1, z1), P(x1, y1, b.z)] as [Pt, Pt],
  };
}

export function Cube({ p, b, cls, style, children }: { p: Proj; b: Block; cls?: string; style?: CSSProperties; children?: ReactNode }) {
  const { P } = p;
  const f = faces(p, b);
  const x1 = b.x + b.w, y1 = b.y + b.d;
  const mid = b.z + b.h / 2;
  let label = null;
  if (b.label && b.side === 'l') { const [X, Y] = P(b.x, y1, mid); label = <text className="blk__label" transform={`matrix(0.866,0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} x="10" y="4">{b.label}</text>; }
  if (b.label && b.side === 'r') { const [X, Y] = P(x1, y1, mid); label = <text className="blk__label" transform={`matrix(0.866,-0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} x="10" y="4">{b.label}</text>; }
  return (
    <g className={`blk blk--${b.tone}${cls ? ` ${cls}` : ''}`} style={style}>
      <polygon className="blk__l" points={f.left} />
      <polygon className="blk__r" points={f.right} />
      <polygon className="blk__top" points={f.top} />
      <polyline className="blk__rim" points={f.rim} />
      <line className="blk__rim" x1={f.edge[0][0]} y1={f.edge[0][1]} x2={f.edge[1][0]} y2={f.edge[1][1]} />
      {label}
      {children}
    </g>
  );
}
