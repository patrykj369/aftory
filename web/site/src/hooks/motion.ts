// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Small DOM helpers that do not need GSAP: reveal-on-enter, pausing CSS
// loops off screen, and an in-view flag for the footer.
import { useEffect, useRef, useState, type RefObject } from 'react';

/** Adds `is-in` to every [data-reveal] element once it enters the viewport. */
export function useRevealAll(deps: unknown[] = []): void {
  useEffect(() => {
    const els = Array.from(document.querySelectorAll<HTMLElement>('[data-reveal]:not(.is-in), [data-split]:not(.is-in)'));
    if (!('IntersectionObserver' in window)) {
      els.forEach((e) => e.classList.add('is-in'));
      return;
    }
    const io = new IntersectionObserver(
      (entries) => {
        for (const en of entries) {
          if (en.isIntersecting) {
            en.target.classList.add('is-in');
            io.unobserve(en.target);
          }
        }
      },
      { rootMargin: '0px 0px -8% 0px', threshold: 0.12 },
    );
    els.forEach((e) => io.observe(e));
    return () => io.disconnect();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
}

/**
 * Opens the page at the section named in the address. The front page is drawn by
 * the browser, so the section does not exist yet when the browser looks for it.
 * Heights settle once the scenes and the font are in, so it aims again until
 * then, unless the visitor has already started to scroll.
 */
export function useHashOnOpen(): void {
  useEffect(() => {
    const id = decodeURIComponent(window.location.hash.slice(1));
    if (!id || id === 'top') return;
    let left = 20;
    const stop = () => { left = 0; };
    const mine = ['wheel', 'touchstart', 'keydown', 'pointerdown'] as const;
    mine.forEach((e) => window.addEventListener(e, stop, { passive: true, once: true }));
    const aim = () => {
      if (left-- <= 0) return;
      const el = document.getElementById(id);
      const off = parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0;
      if (el && Math.abs(el.getBoundingClientRect().top - off) > 2) el.scrollIntoView({ behavior: 'instant' });
      timer = window.setTimeout(aim, 100);
    };
    let timer = 0;
    aim();
    return () => { window.clearTimeout(timer); mine.forEach((e) => window.removeEventListener(e, stop)); };
  }, []);
}

/** Pauses CSS animations inside sections that are off screen (adds `is-off`). */
export function usePauseOffscreen(): void {
  useEffect(() => {
    if (!('IntersectionObserver' in window)) return;
    const io = new IntersectionObserver(
      (entries) => entries.forEach((e) => e.target.classList.toggle('is-off', !e.isIntersecting)),
      { rootMargin: '150px 0px' },
    );
    document.querySelectorAll('main > section, main > div, footer').forEach((el) => io.observe(el));
    return () => io.disconnect();
  }, []);
}

/** True while the element is (roughly) on screen; used to pause loops off-screen. */
export function useInView<T extends HTMLElement>(margin = '200px'): [RefObject<T | null>, boolean] {
  const ref = useRef<T | null>(null);
  const [inView, setInView] = useState(false);
  useEffect(() => {
    const el = ref.current;
    if (!el || !('IntersectionObserver' in window)) {
      setInView(true);
      return;
    }
    const io = new IntersectionObserver(([e]) => setInView(!!e?.isIntersecting), { rootMargin: margin });
    io.observe(el);
    return () => io.disconnect();
  }, [margin]);
  return [ref, inView];
}

/** Live result of a media query (no SSR here, so the first value is already right). */
export function useMedia(query: string): boolean {
  const [on, setOn] = useState(() => window.matchMedia(query).matches);
  useEffect(() => {
    const mq = window.matchMedia(query);
    const ch = () => setOn(mq.matches);
    ch();
    mq.addEventListener('change', ch);
    return () => mq.removeEventListener('change', ch);
  }, [query]);
  return on;
}
