// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Synthetic demonstration data for the public website. Not customer data,
// not a real vulnerability. The aggregation mirrors docs/05 §4.4 in a
// simplified form so the page never shows a state the product rules forbid.

export type NodeState = 'affected' | 'fixed' | 'pending' | 'stale' | 'conflict' | 'unknown';
export type InstallationState = NodeState | 'partial';

export type Reason =
  | 'runtimeVulnerable'
  | 'runtimeFixed'
  | 'noSource'
  | 'downloadOnly'
  | 'deployNoRuntime'
  | 'rollback'
  | 'expired'
  | 'scopeUnconfirmed'
  | 'declarationOnly';

export interface NodeSnapshot {
  id: string;
  state: NodeState;
  reason: Reason;
}

export interface InstallationSnapshot {
  id: string;
  customer: string;
  scopeConfirmed: boolean;
  nodes: NodeSnapshot[];
}

export interface Step {
  day: number;
  installations: InstallationSnapshot[];
}

const unresolvedPriority: NodeState[] = ['conflict', 'unknown', 'stale', 'pending'];

/** Aggregates node states into an installation state (docs/05 §4.4, simplified). */
export function aggregate(inst: InstallationSnapshot): InstallationState {
  const states = inst.nodes.map((n) => n.state);
  if (states.includes('affected')) return 'affected';
  if (!inst.scopeConfirmed || states.length === 0) return 'partial';
  for (const s of unresolvedPriority) if (states.includes(s)) return s;
  return 'fixed';
}

type Row = [customer: string, scope: boolean, nodes: [string, NodeState, Reason][]];

function step(day: number, rows: Row[]): Step {
  return {
    day,
    installations: rows.map(([customer, scopeConfirmed, nodes], i) => ({
      id: `inst-${i + 1}`,
      customer,
      scopeConfirmed,
      nodes: nodes.map(([id, state, reason]) => ({ id, state, reason })),
    })),
  };
}

export const steps: Step[] = [
  step(0, [
    ['A', true, [['a-app', 'affected', 'runtimeVulnerable'], ['a-api', 'affected', 'runtimeVulnerable']]],
    ['B', true, [['b-app', 'unknown', 'noSource']]],
    ['C', false, [['c-app', 'affected', 'runtimeVulnerable'], ['c-api', 'unknown', 'noSource']]],
    ['D', true, [['d-app', 'affected', 'runtimeVulnerable']]],
  ]),
  step(2, [
    ['A', true, [['a-app', 'pending', 'deployNoRuntime'], ['a-api', 'pending', 'deployNoRuntime']]],
    ['B', true, [['b-app', 'unknown', 'downloadOnly']]],
    ['C', false, [['c-app', 'affected', 'runtimeVulnerable'], ['c-api', 'unknown', 'noSource']]],
    ['D', true, [['d-app', 'unknown', 'declarationOnly']]],
  ]),
  step(5, [
    ['A', true, [['a-app', 'fixed', 'runtimeFixed'], ['a-api', 'pending', 'deployNoRuntime']]],
    ['B', true, [['b-app', 'unknown', 'downloadOnly']]],
    ['C', false, [['c-app', 'fixed', 'runtimeFixed'], ['c-api', 'fixed', 'runtimeFixed']]],
    ['D', true, [['d-app', 'fixed', 'runtimeFixed']]],
  ]),
  step(9, [
    ['A', true, [['a-app', 'fixed', 'runtimeFixed'], ['a-api', 'fixed', 'runtimeFixed']]],
    ['B', true, [['b-app', 'unknown', 'downloadOnly']]],
    ['C', true, [['c-app', 'fixed', 'runtimeFixed'], ['c-api', 'affected', 'rollback']]],
    ['D', true, [['d-app', 'fixed', 'runtimeFixed']]],
  ]),
  step(40, [
    ['A', true, [['a-app', 'fixed', 'runtimeFixed'], ['a-api', 'fixed', 'runtimeFixed']]],
    ['B', true, [['b-app', 'unknown', 'downloadOnly']]],
    ['C', true, [['c-app', 'fixed', 'runtimeFixed'], ['c-api', 'affected', 'rollback']]],
    ['D', true, [['d-app', 'stale', 'expired']]],
  ]),
];

/** Counts installations per aggregated state; totals always add up to the scope. */
export function summarize(s: Step): Record<InstallationState, number> {
  const out: Record<InstallationState, number> = {
    affected: 0, fixed: 0, pending: 0, stale: 0, conflict: 0, unknown: 0, partial: 0,
  };
  for (const inst of s.installations) out[aggregate(inst)] += 1;
  return out;
}
