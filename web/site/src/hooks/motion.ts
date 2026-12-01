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
