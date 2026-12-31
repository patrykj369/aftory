// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The question about strategies while somebody writes it, and the same question as the API takes it (docs/116 §4, §5).
import type { SubjectRef } from '../../api/knownIssues';
import type { PatchBranch, PatchBranchPlanInput, PatchComparisonDocument, PatchEstimate, PatchStrategyRequest } from '../../api/patchStrategies';
import { needDraftsOf, needInputs, type NeedDraft } from '../NeedsFields';

export type Subject = Pick<SubjectRef, 'kind' | 'id' | 'identifier'>;

export interface Hours {
  from: string;
  to: string;
}

export const branchHours = ['development', 'testing', 'release', 'maintenance'] as const;
export const costHours = ['rolloutDirect', 'rolloutViaIntermediate', 'rolloutWithEnvironment', 'customerService'] as const;
export const teams = ['development', 'testing', 'rollout', 'service'] as const;

export interface BranchDraft {
  fix: PatchBranch['fix'];
  fixNote: string;
  label: string;
  /** Only a question asked over the API names another release to start from than the newest one. */
  basedOn: string | null;
  /** What the release with the fix needs, when it is something else than the release it is based on. */
  needs: { list: NeedDraft[]; complete: boolean } | null;
  /** The only releases that may go straight to it, when a person chose them. */
  updatesFrom: string[] | null;
  months: string;
  hours: Record<(typeof branchHours)[number], Hours>;
}

export interface OwnStrategy {
  row: number;
  name: string;
  plans: Record<string, Required<Omit<PatchBranchPlanInput, 'branch'>>>;
}

export interface Draft {
  title: string;
  startsOn: string;
  deadline: string;
  limit: string;
  /** Null as long as nobody chose: Aftory then says which channel it takes. Empty: there is none. */
  lts: string | null;
  newest: string | null;
  backports: string[];
  source: string;
  branches: Record<string, BranchDraft>;
  costs: Record<(typeof costHours)[number], Hours>;
  capacity: Record<(typeof teams)[number], string>;
  own: OwnStrategy[];
}

const noHours: Hours = { from: '', to: '' };
export const emptyBranch: BranchDraft = {
  fix: 'unknown',
  fixNote: '',
  label: '',
  basedOn: null,
  needs: null,
  updatesFrom: null,
  months: '',
  hours: { development: noHours, testing: noHours, release: noHours, maintenance: noHours },
};

const text = (n: number | null | undefined) => (n === null || n === undefined ? '' : String(n));
const hours = (e: PatchEstimate | null | undefined): Hours => ({ from: text(e?.from), to: text(e?.to) });
const all = <K extends string, T>(keys: readonly K[], of: (key: K) => T) => Object.fromEntries(keys.map((k) => [k, of(k)])) as Record<K, T>;

/** The day of the person who looks, as a date field takes it. */
export const localDay = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/** The draft of a request that was asked before, or an empty one. */
export function draftOf(request: PatchStrategyRequest | null, today: string, deadline: string | null): Draft {
  const day = (iso: string | null | undefined) => (iso ? localDay(new Date(iso)) : '');
  const branches = (request?.branches ?? []).filter((b) => b !== null);
  const sources = [
    ...branches.flatMap((b) => [b.development, b.testing, b.release, b.maintenance]),
    request?.costs?.rolloutDirect,
    request?.costs?.rolloutViaIntermediate,
    request?.costs?.rolloutWithEnvironment,
    request?.costs?.customerService,
  ];
  return {
    title: request?.title ?? '',
    startsOn: request?.startsOn ?? today,
    deadline: day(request?.deadline ?? (request?.noDeadline ? null : deadline)),
    limit: text(request?.undecidedLimitPercent) || '20',
    lts: request?.ltsBranch ?? null,
    newest: request?.newestBranch ?? null,
    backports: request?.backportBranches ?? [],
    source: sources.find((e) => e?.source)?.source ?? '',
    branches: Object.fromEntries(
      branches.map((b) => [
        b.name ?? '',
        {
          fix: b.fix ?? 'unknown',
          fixNote: b.fixNote ?? '',
          label: b.planned?.label ?? '',
          basedOn: b.planned?.basedOnReleaseId ?? null,
          needs: b.planned?.needs ? { list: needDraftsOf(b.planned.needs), complete: b.planned.complete ?? false } : null,
          updatesFrom: b.planned?.fromReleaseIds ?? null,
          months: text(b.maintenanceMonths),
          hours: all(branchHours, (k) => hours(b[k])),
        },
      ]),
    ),
    costs: all(costHours, (k) => hours(request?.costs?.[k])),
    capacity: all(teams, (k) => text(request?.capacity?.[k])),
    own: (request?.strategies ?? [])
      .filter((s) => s !== null)
      .filter((s) => !templates.some((k) => k === s.key))
      .map((s, row) => ({
        row,
        name: s.name ?? '',
        plans: Object.fromEntries(
          (s.branches ?? [])
            .filter((p) => p !== null)
            .map((p) => [p.branch ?? '', { action: p.action ?? 'not_covered', moveTo: p.moveTo ?? null, reason: p.reason ?? null }]),
        ),
      })),
  };
}

const templates = ['newest_only', 'newest_and_lts', 'every_supported', 'chosen_branches'] as const;

const estimate = (h: Hours, source: string): PatchEstimate | null =>
  h.from === '' && h.to === '' ? null : { from: Number(h.from || h.to), to: Number(h.to || h.from), source: source.trim() || null };

const planned = (b: BranchDraft) =>
  b.fix !== 'not_possible' && (b.label.trim() || b.basedOn || b.needs || b.updatesFrom)
    ? {
        label: b.label.trim() || null,
        basedOnReleaseId: b.basedOn,
        needs: b.needs && needInputs(b.needs.list),
        complete: b.needs && b.needs.complete,
        fromReleaseIds: b.updatesFrom,
      }
    : null;

/**
 * A question without strategies of one's own gets the ready ones from the server. Once there is an own one, the ready ones
 * have to be written out as well, so they come from the last answer (`built`).
 */
export function requestOf(draft: Draft, productId: string, subject: Subject, built: PatchComparisonDocument | null): PatchStrategyRequest {
  const names = built?.branches.map((b) => b.name) ?? Object.keys(draft.branches);
  return {
    productId,
    ...(subject.kind === 'known_issue' ? { knownIssueId: subject.id } : { vulnerabilityId: subject.identifier }),
    title: draft.title.trim() || null,
    startsOn: draft.startsOn || null,
    deadline: draft.deadline ? new Date(`${draft.deadline}T23:59:59`).toISOString() : null,
    noDeadline: !draft.deadline,
    undecidedLimitPercent: draft.limit === '' ? null : Number(draft.limit),
    ltsBranch: draft.lts,
    newestBranch: draft.newest,
    backportBranches: draft.backports,
    branches: names.map((name) => {
      const b = draft.branches[name] ?? emptyBranch;
      return {
        name,
        fix: b.fix,
        fixNote: b.fixNote.trim() || null,
        planned: planned(b),
        maintenanceMonths: b.months === '' ? null : Number(b.months),
        ...all(branchHours, (k) => estimate(b.hours[k], draft.source)),
      };
    }),
    costs: all(costHours, (k) => estimate(draft.costs[k], draft.source)),
    capacity: all(teams, (k) => (draft.capacity[k] === '' ? null : Number(draft.capacity[k]))),
    strategies:
      draft.own.length === 0
        ? null
        : [
            ...(built?.strategies ?? [])
              // A ready one that fixes a channel where the team says no fix can be made has nothing to offer any more.
              .filter((s) => s.template && s.branches.every((b) => b.action !== 'fix_here' || draft.branches[b.branch]?.fix !== 'not_possible'))
              .map((s) => ({ key: s.key, name: null, branches: s.branches.map(({ branch, action, moveTo, reason }) => ({ branch, action, moveTo, reason })) })),
            ...draft.own.map((s) => ({
              key: null,
              name: s.name.trim(),
              branches: names.map((branch) => ({ branch, ...(s.plans[branch] ?? { action: 'not_covered' as const, moveTo: null, reason: null }) })),
            })),
          ],
  };
}
