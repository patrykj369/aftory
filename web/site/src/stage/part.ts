// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What a part of the page asks of the stage: a world, camera shots along its
// own scroll progress, what changes with that progress, and labels in the set.
import type { NodeState } from '../demo/ledger';
import type { World } from './engine';
import type { Shot, V3 } from './shots';

export interface Clock {
  /** seconds since the stage started, and since the last frame */
  t: number; dt: number;
  /** seconds since the lights came on */
  intro: number;
  /** the visitor's pointer, −1..1 both ways, smoothed */
  pointer: readonly [number, number];
  /** a portrait window: text sits below (or above) the picture instead of beside it */
  tall: boolean;
}
/** How far the picture falls off behind text: from the left, the right, the bottom and the top. */
export type Shade = readonly [left: number, right: number, bottom: number, top: number];
export const shadeFor = (k: number, tall: boolean, side: 'left' | 'right' = 'left'): Shade => (tall ? [0, 0, k, 0] : side === 'left' ? [k, 0, 0, 0] : [0, k, 0, 0]);
/** A label over a point of the set. Its element carries data-tag with the same key. */
export interface Tag {
  key: string;
  at(p: number, c: Clock): V3;
  show(p: number, c: Clock): boolean;
  state?(p: number): { state: NodeState; version: string };
  /** a button over a moving thing: not kept inside the window, and told the size of a metre there (--m, in pixels) */
  free?: boolean;
}
export interface Part {
  readonly world: World;
  readonly shots: readonly Shot[];
  readonly tags: readonly Tag[];
  /** when each caption of the section is shown, in the order of its [data-cap] elements */
  readonly caps?: readonly (readonly [from: number, to: number])[];
  /** `p`: progress through the pinned part, below 0 while it comes in and above 1 while it leaves.
   *  Returns how much of the picture gives way to the page (0..1) and to text. */
  update(p: number, c: Clock): { fade: number; shade: Shade };
  /** how much the camera follows the pointer, 1 by default */
  sway?: number;
  /** the part that runs into this one in the same world: one take, the camera goes on without a cut */
  after?: string;
  /** something is happening by itself: every frame is drawn although nobody scrolls */
  busy?: boolean;
}

/** On a screen faster than 60 a second, a graphics card that cannot keep up would show one picture for 8 ms and the
 *  next for 25. Pictures at an even pace look smoother: one for every so many refreshes, and never slower than
 *  about 55 a second. `beat`: milliseconds between two refreshes, `ms`: how long the card works on a picture,
 *  `now`: the pace so far, which is not given up for a small change. */
export function pace(beat: number, ms: number, now: number): number {
  const most = Math.max(1, Math.floor(18.5 / beat));
  if (!beat || !ms || most < 2) return 1;
  const need = Math.min(most, Math.max(1, Math.ceil(ms / (0.8 * beat))));
  return need < now && ms > 0.6 * (now - 1) * beat ? Math.min(now, most) : need;
}

/** What the visitor has picked among the integrations: set by the page, read by the set. */
export const orbit: { sel: number | null } = { sel: null };
/** On how many of the three installations the fix is confirmed right now: told by the set, shown by the page. */
export const verdict: { tell: ((confirmed: number) => void) | null } = { tell: null };
/** Which of the install commands is being typed (from 1), 0 before the first, one more than there are when all have run. */
export const setup: { tell: ((command: number) => void) | null } = { tell: null };
