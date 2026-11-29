// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// GSAP is not part of the first download. The page renders and becomes
// interactive with React alone; the motion module (GSAP + plugins, see
// ./gsap.ts) arrives as a separate chunk right after, and each scene sets
// itself up once it is there. Cleanup works whether or not it has arrived.
import { useEffect, type DependencyList } from 'react';

export type Motion = typeof import('./gsap');
let loading: Promise<Motion> | null = null;
export const loadMotion = (): Promise<Motion> => (loading ??= import('./gsap'));

/** Runs `setup` with the motion module once it is loaded; its return value is the cleanup. */
export function useMotion(setup: (m: Motion) => void | (() => void), deps: DependencyList = []): void {
  useEffect(() => {
    let dead = false;
    let undo: void | (() => void);
    loadMotion().then((m) => { if (!dead) undo = setup(m); });
    return () => { dead = true; undo?.(); };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
}
