// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The "forty days" story: node states of one installation after each event.
// Validated against the aggregation rules in demo.test.tsx.
import type { NodeState, InstallationSnapshot } from './ledger';

export type Kind = 'download' | 'pipeline' | 'runtime' | 'change' | 'expiry';
export interface Beat { kind: Kind; day: number; targets: number[]; nodes: NodeState[]; versions: string[] }

export const beats: Beat[] = [
  { kind: 'download', day: 0, targets: [0, 1, 2], nodes: ['unknown', 'unknown', 'unknown'], versions: ['4.2.0', '4.2.0', '4.2.0'] },
  { kind: 'pipeline', day: 2, targets: [0, 1, 2], nodes: ['pending', 'pending', 'pending'], versions: ['4.2.1', '4.2.1', '4.2.1'] },
  { kind: 'runtime', day: 5, targets: [0, 1, 2], nodes: ['fixed', 'fixed', 'fixed'], versions: ['4.2.1', '4.2.1', '4.2.1'] },
  { kind: 'change', day: 9, targets: [1], nodes: ['fixed', 'affected', 'fixed'], versions: ['4.2.1', '4.2.0', '4.2.1'] },
  { kind: 'expiry', day: 40, targets: [2], nodes: ['fixed', 'affected', 'stale'], versions: ['4.2.1', '4.2.0', '4.2.1'] },
];

export function beatInstallation(b: Beat): InstallationSnapshot {
  return {
    id: 'story', customer: 'C', scopeConfirmed: true,
    nodes: b.nodes.map((s, i) => ({ id: `n${i}`, state: s, reason: 'noSource' })),
  };
}
