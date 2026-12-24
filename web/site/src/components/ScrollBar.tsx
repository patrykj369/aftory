// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A thin line at the top of the window: how much of the page has been read.
import { useEffect, useRef } from 'react';

export default function ScrollBar() {
  const bar = useRef<HTMLElement | null>(null);
  useEffect(() => {
    let raf = 0;
    const calc = () => {
      raf = 0;
      const h = document.documentElement.scrollHeight - window.innerHeight;
      if (bar.current) bar.current.style.transform = `scaleX(${h > 0 ? (window.scrollY / h).toFixed(4) : 0})`;
    };
    const on = () => { if (!raf) raf = requestAnimationFrame(calc); };
    calc();
    window.addEventListener('scroll', on, { passive: true });
    return () => { window.removeEventListener('scroll', on); if (raf) cancelAnimationFrame(raf); };
  }, []);
  return <div className="scrollbar" aria-hidden="true"><i ref={bar} /></div>;
}
