// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The last word of the hero title tries a few stops along the way
// (download, deploy) and lands on the real one. It runs one cycle and stops,
// waits while the hero is off screen, and stays put with reduced motion.
import { useEffect, useRef, useState } from 'react';
import { useReducedMotion } from '../hooks/motion';

export default function RotWord({ final, tries, start = 2600, step = 1900 }: { final: string; tries: string[]; start?: number; step?: number }) {
  const reduced = useReducedMotion();
  const words = [final, ...tries, final];
  const [i, setI] = useState(0);
  const ref = useRef<HTMLSpanElement | null>(null);
  useEffect(() => {
    if (reduced) return;
    let k = 0, timer = 0, visible = true;
    const tick = () => {
      if (!visible) { timer = window.setTimeout(tick, 600); return; }
      k += 1;
      setI(k);
      if (k < words.length - 1) timer = window.setTimeout(tick, step);
    };
    timer = window.setTimeout(tick, start);
    const io = new IntersectionObserver(([e]) => { visible = !!e?.isIntersecting; });
    if (ref.current) io.observe(ref.current);
    return () => { window.clearTimeout(timer); io.disconnect(); };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [reduced, final]);
  const w = reduced ? final : words[i] ?? final;
  return (
    <span className="rot" ref={ref}>
      <span className="rot__w" key={`${i}-${w}`}>
        {Array.from(w).map((ch, j) => <span key={j} style={{ animationDelay: `${j * 28}ms` }}>{ch}</span>)}
      </span>
    </span>
  );
}
