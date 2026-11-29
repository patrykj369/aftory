// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Small exact Evidence Gap Planner used by the website demo. Objective
// (docs/05 §5): maximise unique covered gaps, then minimise cost, then
// number of actions, then break ties deterministically by action ids.

export interface Gap { id: string }
export interface Action { id: string; minutes: number; covers: string[]; needsContact: boolean }

export interface PlanInput {
  gaps: Gap[];
  actions: Action[];
  budget: number;
  allowContact: boolean;
}

export interface PlanResult {
  selected: string[];
  covered: string[];
  uncovered: string[];
  minutes: number;
  mode: 'optimal';
}

const MAX_EXACT_ACTIONS = 18;

export function plan(input: PlanInput): PlanResult {
  const allowed = input.actions
    .filter((a) => a.minutes >= 0 && (input.allowContact || !a.needsContact))
    .sort((a, b) => a.id.localeCompare(b.id));
  if (allowed.length > MAX_EXACT_ACTIONS) throw new Error('demo planner supports only small exact problems');
  const gapIds = new Set(input.gaps.map((g) => g.id));

  let best: { mask: number; cover: number; cost: number; count: number; key: string } | null = null;
  const total = 1 << allowed.length;
  for (let mask = 0; mask < total; mask++) {
    let cost = 0;
    let count = 0;
    const cov = new Set<string>();
    const ids: string[] = [];
    for (let i = 0; i < allowed.length; i++) {
      if (!(mask & (1 << i))) continue;
      const a = allowed[i]!;
      cost += a.minutes;
      count++;
      ids.push(a.id);
      for (const g of a.covers) if (gapIds.has(g)) cov.add(g);
    }
    if (cost > input.budget) continue;
    const key = ids.join(',');
    const cand = { mask, cover: cov.size, cost, count, key };
    if (
      !best ||
      cand.cover > best.cover ||
      (cand.cover === best.cover && cand.cost < best.cost) ||
      (cand.cover === best.cover && cand.cost === best.cost && cand.count < best.count) ||
      (cand.cover === best.cover && cand.cost === best.cost && cand.count === best.count && cand.key < best.key)
    ) best = cand;
  }

  const selected = allowed.filter((_, i) => best!.mask & (1 << i));
  const covered = new Set<string>();
  for (const a of selected) for (const g of a.covers) if (gapIds.has(g)) covered.add(g);
  return {
    selected: selected.map((a) => a.id),
    covered: input.gaps.filter((g) => covered.has(g.id)).map((g) => g.id),
    uncovered: input.gaps.filter((g) => !covered.has(g.id)).map((g) => g.id),
    minutes: best!.cost,
    mode: 'optimal',
  };
}

// Synthetic scenario: costs are operator declarations, not measured savings.
export const demoGaps: Gap[] = [
  { id: 'g1' }, { id: 'g2' }, { id: 'g3' }, { id: 'g4' }, { id: 'g5' }, { id: 'g6' }, { id: 'g7' },
];

export const demoActions: Action[] = [
  { id: 'monitoring', minutes: 20, covers: ['g1', 'g2', 'g3', 'g4'], needsContact: false },
  { id: 'apiRead', minutes: 15, covers: ['g4', 'g5'], needsContact: false },
  { id: 'topology', minutes: 10, covers: ['g6'], needsContact: true },
  { id: 'customerReport', minutes: 30, covers: ['g5', 'g6', 'g7'], needsContact: true },
  { id: 'manualCheck', minutes: 25, covers: ['g7'], needsContact: true },
  { id: 'perNode', minutes: 70, covers: ['g1', 'g2', 'g3', 'g4', 'g5'], needsContact: false },
];
