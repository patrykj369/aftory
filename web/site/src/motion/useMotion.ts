// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// GSAP is not part of the first download. The page renders and becomes
// interactive with React alone; the motion module (GSAP + plugins, see
// ./gsap.ts) arrives as a separate chunk right after, and each scene sets
// itself up once it is there. Cleanup works whether or not it has arrived.
import { useEffect, type DependencyList } from 'react';

export type Motion = typeof import('./gsap');
let loading: Promise<Motion> | null = null;
export const loadMotion = (): Promise<Motion> => (loading ??= import('./gsap'));

/** Runs `setup` with the motion module once it is loaded; its return value is the cleanup.
 *  `idle`: scenes far below the fold set up when the main thread is free, so their
 *  timelines do not add to one long task at start-up. */
export function useMotion(setup: (m: Motion) => void | (() => void), deps: DependencyList = [], idle = false): void {
  useEffect(() => {
    let dead = false, handle = 0;
    let undo: void | (() => void);
    const run = (m: Motion) => { if (!dead) undo = setup(m); };
    loadMotion().then((m) => {
      if (!idle) return run(m);
      handle = typeof requestIdleCallback === 'function' ? requestIdleCallback(() => run(m), { timeout: 1500 }) : setTimeout(() => run(m), 200) as unknown as number;
    });
    return () => {
      dead = true;
      if (handle) { if (typeof cancelIdleCallback === 'function') cancelIdleCallback(handle); else clearTimeout(handle); }
      undo?.();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
}
