// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A grid of coloured Afis behind a glass card, the same idea as the final
// section: sharp around the card, softly blurred through it.
// Static on purpose. The cards do not use a live backdrop blur: each one
// holds its own copy of this grid (.glass__bg), blurred once and lined up
// with the grid outside, so scrolling and the animations inside the cards
// never re-blur anything.
import { AFI_BODY } from './AfiFigure';

const FILLS = ['#D1EE91', '#9DDBB4', '#A9C6EF', '#E9C583', '#FFAAA3', '#B0B8C4'];

export default function GlassAfis({ cols, rows, seed = 0 }: { cols: number; rows: number; seed?: number }) {
  return (
    <div className="gafis" aria-hidden="true" style={{ gridTemplateColumns: `repeat(${cols}, 1fr)`, gridTemplateRows: `repeat(${rows}, 1fr)` }}>
      {Array.from({ length: cols * rows }, (_, i) => {
        const f = FILLS[(i * 7 + seed * 3 + Math.floor(i / cols)) % FILLS.length];
        const happy = (i * 13 + seed) % 11 === 0;
        return (
          <svg key={i} viewBox="0 0 160 160" className="gafis__afi" style={{ rotate: `${((i * 37 + seed * 11) % 13) - 6}deg` }}>
            <path d={AFI_BODY} fill={f} />
            {happy
              ? <path d="M54 82 Q62 66 70 82 M90 82 Q98 66 106 82" fill="none" stroke="#22281d" strokeWidth="6" strokeLinecap="round" />
              : <g fill="#22281d"><rect x="57" y="73" width="11" height="19" rx="5.5" /><rect x="92" y="73" width="11" height="19" rx="5.5" /></g>}
          </svg>
        );
      })}
    </div>
  );
}
