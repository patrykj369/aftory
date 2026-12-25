// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The colours of the set that differ between the dark and the light theme: the
// light of each state, and what Aftory's own views are painted with. They are
// chosen once, before a stage is built; a change of theme builds it anew.
import type { NodeState } from '../demo/ledger';

/** Light of a state: colour (linear) and level. Always shown with an icon and a word beside it. */
export type Glow = readonly [r: number, g: number, b: number, level: number];
const night = {
  glow: {
    off: [0.2, 0.42, 1, 0], unknown: [0.2, 0.26, 0.38, 0.05], pending: [0.07, 0.2, 1, 0.46], fixed: [0.2, 0.47, 1, 1],
    affected: [1, 0.035, 0.05, 1], stale: [1, 0.42, 0.06, 0.42], conflict: [1, 0.42, 0.06, 0.42],
  } as Record<NodeState | 'off', Glow>,
  view: {
    bg: '#0a1424', head: '#0c1729', line: 'rgba(200,220,255,0.12)', frame: 'rgba(200,220,255,0.24)', text: '#f2f6fc', muted: '#9fb0ca', accent: '#80b5ff', dim: '#6f819e', bar: '#3b78f0',
    note: '#0c1a30', noteLine: 'rgba(128,181,255,0.42)', off: '#111d31', plate: '#04070c', plateText: '#eef3fc', plateDim: '#8fa2c0', face: '#060a12', seal: '#080e1a',
  },
  ink: { fixed: '#4fd19a', pending: '#80b5ff', affected: '#ff6b70', stale: '#f2bd5c', unknown: '#7d8ca6', conflict: '#f2bd5c' } as Record<NodeState, string>,
  /** what a part of a view not written yet is covered with (linear) */
  blank: [0.003, 0.007, 0.0176] as [number, number, number],
};
const day: typeof night = {
  glow: {
    off: [0.05, 0.2, 0.9, 0], unknown: [0.2, 0.26, 0.38, 0.25], pending: [0.02, 0.14, 1, 0.8], fixed: [0.02, 0.16, 1, 1],
    affected: [1, 0.01, 0.02, 1], stale: [1, 0.3, 0.01, 0.8], conflict: [1, 0.3, 0.01, 0.8],
  },
  view: {
    bg: '#ffffff', head: '#edf2fb', line: 'rgba(16,28,50,0.14)', frame: 'rgba(16,28,50,0.26)', text: '#101c32', muted: '#4c5d7a', accent: '#1d55c9', dim: '#66758f', bar: '#2968e8',
    note: '#edf3ff', noteLine: 'rgba(41,104,232,0.5)', off: '#edf2fb', plate: '#f4f7fd', plateText: '#101c32', plateDim: '#4c5d7a', face: '#fbfcff', seal: '#ffffff',
  },
  ink: { fixed: '#0b6b45', pending: '#1d55c9', affected: '#c4161f', stale: '#8a5200', unknown: '#66758f', conflict: '#8a5200' },
  blank: [1, 1, 1],
};
export const GLOW = { ...night.glow }, VIEW = { ...night.view }, INK = { ...night.ink }, BLANK = [...night.blank] as [number, number, number];
export function paint(light: boolean) {
  const p = light ? day : night;
  Object.assign(GLOW, p.glow); Object.assign(VIEW, p.view); Object.assign(INK, p.ink); Object.assign(BLANK, p.blank);
}
