// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Flat isometric blocks drawn as SVG polygons. A block is a library, a
// component or a version in one installation. Colours come from the canonical
// palette; motion is CSS transforms on the block groups only.
import type { CSSProperties } from 'react';

export type Tone = 'paper' | 'ink' | 'affected' | 'lime' | 'review' | 'stale';
export type Block = { id: string; x: number; y: number; z: number; w: number; d: number; h: number; label?: string; side?: 'l' | 'r'; tone: Tone };
export type Pt = [number, number];

export function projector(S: number, K: number, OX: number, OY: number) {
  const C = S * 0.866, SN = S * 0.5;
  const P = (x: number, y: number, z: number): Pt => [OX + (x - y) * C, OY + (x + y) * SN - z * K];
  /** Screen offset for moving a block by (dx, dy) grid units. */
  const shift = (dx: number, dy: number, dz = 0) => `translate(${((dx - dy) * C).toFixed(1)}px, ${((dx + dy) * SN - dz * K).toFixed(1)}px)`;
  return { P, C, SN, shift };
}
type Proj = ReturnType<typeof projector>;

const pts = (a: Pt[]) => a.map((p) => `${p[0].toFixed(1)},${p[1].toFixed(1)}`).join(' ');

export function Cube({ p, b, cls, style }: { p: Proj; b: Block; cls?: string; style?: CSSProperties }) {
  const { P } = p;
  const x1 = b.x + b.w, y1 = b.y + b.d, z1 = b.z + b.h;
  const top = pts([P(b.x, b.y, z1), P(x1, b.y, z1), P(x1, y1, z1), P(b.x, y1, z1)]);
  const left = pts([P(b.x, y1, z1), P(x1, y1, z1), P(x1, y1, b.z), P(b.x, y1, b.z)]);
  const right = pts([P(x1, b.y, z1), P(x1, y1, z1), P(x1, y1, b.z), P(x1, b.y, b.z)]);
  const mid = b.z + b.h / 2;
  let label = null;
  if (b.label && b.side === 'l') { const [X, Y] = P(b.x, y1, mid); label = <text transform={`matrix(0.866,0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} x="10" y="4">{b.label}</text>; }
  if (b.label && b.side === 'r') { const [X, Y] = P(x1, y1, mid); label = <text transform={`matrix(0.866,-0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} x="10" y="4">{b.label}</text>; }
  return (
    <g className={`blk blk--${b.tone}${cls ? ` ${cls}` : ''}`} style={style}>
      <polygon className="blk__top" points={top} /><polygon className="blk__l" points={left} /><polygon className="blk__r" points={right} />
      {label}
    </g>
  );
}
