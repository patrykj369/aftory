// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { describe, expect, it } from 'vitest';
import { aggregate, steps, summarize, type InstallationSnapshot } from './ledger';
import { demoActions, demoGaps, plan, type Action } from './planner';

const inst = (scope: boolean, states: string[]): InstallationSnapshot => ({
  id: 'i', customer: 'x', scopeConfirmed: scope,
  nodes: states.map((s, i) => ({ id: `n${i}`, state: s as never, reason: 'noSource' })),
});

describe('installation aggregation', () => {
  it('any affected node makes the installation affected', () => {
    expect(aggregate(inst(true, ['fixed', 'affected']))).toBe('affected');
    expect(aggregate(inst(false, ['affected', 'unknown']))).toBe('affected');
  });
  it('unconfirmed scope never yields fixed', () => {
    expect(aggregate(inst(false, ['fixed', 'fixed']))).toBe('partial');
  });
  it('no nodes is not a pass', () => {
    expect(aggregate(inst(true, []))).toBe('partial');
  });
  it('unresolved priority conflict > unknown > stale > pending', () => {
    expect(aggregate(inst(true, ['pending', 'stale', 'unknown', 'conflict']))).toBe('conflict');
    expect(aggregate(inst(true, ['pending', 'stale', 'unknown']))).toBe('unknown');
    expect(aggregate(inst(true, ['fixed', 'pending', 'stale']))).toBe('stale');
    expect(aggregate(inst(true, ['fixed', 'pending']))).toBe('pending');
  });
  it('fixed only with full scope and all nodes fixed', () => {
    expect(aggregate(inst(true, ['fixed', 'fixed']))).toBe('fixed');
  });
  it('every demo step sums to the full scope', () => {
    for (const s of steps) {
      const total = Object.values(summarize(s)).reduce((a, b) => a + b, 0);
      expect(total).toBe(s.installations.length);
    }
  });
  it('download, deployment and declaration never show as fixed in demo data', () => {
    for (const s of steps) for (const i of s.installations) for (const n of i.nodes) {
      if (['downloadOnly', 'deployNoRuntime', 'declarationOnly'].includes(n.reason)) expect(n.state).not.toBe('fixed');
      if (n.state === 'fixed') expect(n.reason).toBe('runtimeFixed');
    }
  });
});

describe('demo planner', () => {
  it('maximises coverage then minimises cost', () => {
    const r = plan({ gaps: demoGaps, actions: demoActions, budget: 120, allowContact: true });
    expect(r.uncovered).toEqual([]);
    expect(r.selected).toEqual(['customerReport', 'monitoring']);
    expect(r.minutes).toBe(50);
  });
  it('respects the budget and never double counts gaps', () => {
    const r = plan({ gaps: demoGaps, actions: demoActions, budget: 20, allowContact: true });
    expect(r.minutes).toBeLessThanOrEqual(20);
    expect(r.covered.length + r.uncovered.length).toBe(demoGaps.length);
    expect(r.selected).toEqual(['monitoring']);
  });
  it('excludes contact actions when contact is not allowed and keeps gaps visible', () => {
    const r = plan({ gaps: demoGaps, actions: demoActions, budget: 200, allowContact: false });
    expect(r.selected.every((id) => !demoActions.find((a) => a.id === id)!.needsContact)).toBe(true);
    expect(r.uncovered).toEqual(['g6', 'g7']);
  });
  it('matches brute-force optimum on random small problems', () => {
    let seed = 7;
    const rnd = () => ((seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648);
    for (let t = 0; t < 30; t++) {
      const gaps = Array.from({ length: 6 }, (_, i) => ({ id: `g${i}` }));
      const actions: Action[] = Array.from({ length: 6 }, (_, i) => ({
        id: `a${i}`, minutes: Math.floor(rnd() * 30),
        covers: gaps.filter(() => rnd() < 0.35).map((g) => g.id), needsContact: false,
      }));
      const budget = Math.floor(rnd() * 60);
      const r = plan({ gaps, actions, budget, allowContact: true });
      let bestCover = 0;
      for (let m = 0; m < 64; m++) {
        const sel = actions.filter((_, i) => m & (1 << i));
        if (sel.reduce((s, a) => s + a.minutes, 0) > budget) continue;
        bestCover = Math.max(bestCover, new Set(sel.flatMap((a) => a.covers)).size);
      }
      expect(r.covered.length).toBe(bestCover);
      expect(r.minutes).toBeLessThanOrEqual(budget);
    }
  });
});

import { beats, beatInstallation } from '../components/Story';

import { copy } from '../i18n';

describe('story pipeline copy', () => {
  it('has a stage, a ticket claim and a day label for every beat in both languages', () => {
    for (const lang of ['en', 'pl'] as const) {
      const s = copy[lang].story;
      expect(s.steps).toHaveLength(beats.length);
      expect(s.claims).toHaveLength(beats.length);
      expect(s.nodes).toHaveLength(beats[0]!.nodes.length);
      for (const b of beats) expect(s.dayShort(b.day)).toMatch(/\d{2}$/);
    }
  });
});

describe('story beats', () => {
  it('follow the evidence rules for each event', () => {
    expect(beats.map((b) => aggregate(beatInstallation(b)))).toEqual(['unknown', 'pending', 'fixed', 'affected', 'affected']);
  });
  it('only a runtime event can make a node fixed', () => {
    for (let i = 0; i < beats.length; i++) {
      const prev = beats[i - 1]?.nodes ?? [];
      beats[i]!.nodes.forEach((s, n) => {
        if (s === 'fixed' && prev[n] !== 'fixed') expect(beats[i]!.kind).toBe('runtime');
      });
    }
  });
});
