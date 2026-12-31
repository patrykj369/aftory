// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { type FormEvent } from 'react';
import type { EnvironmentComponent } from '../../api/environment';
import type { ReleaseName } from '../../api/knownIssues';
import type { PatchBranch, PatchComparisonDocument } from '../../api/patchStrategies';
import type { UpgradePolicy } from '../../api/upgrades';
import { useI18n } from '../../i18n/I18nProvider';
import { NeedsFields, needDrafts } from '../NeedsFields';
import { branchHours, costHours, emptyBranch, teams, type BranchDraft, type Draft, type Hours, type OwnStrategy } from './request';

/** What is written down about releases and environments: the start for a release that does not exist yet. */
export interface Rules {
  policy: UpgradePolicy;
  components: EnvironmentComponent[];
}

const maxOwn = 4;
const fixes: BranchDraft['fix'][] = ['unknown', 'possible', 'not_possible'];

/** From and to, in hours. Empty is "not known"; a zero has to be written (docs/116 §5). */
function HoursField({ label, value, onChange }: { label: string; value: Hours; onChange: (value: Hours) => void }) {
  const { t } = useI18n();
  const field = (part: keyof Hours) => (
    <input
      type="number"
      min={part === 'to' && value.from ? value.from : 0}
      step="any"
      inputMode="decimal"
      value={value[part]}
      aria-label={`${label}, ${t(`strategy.${part}`)}`}
      placeholder={t(`strategy.${part}`)}
      onChange={(e) => onChange({ ...value, [part]: e.target.value })}
    />
  );
  return (
    <div className="field strategy-hours" role="group" aria-label={label}>
      <span>{label}</span>
      <span className="strategy-hours__pair">
        {field('from')}
        {field('to')}
      </span>
    </div>
  );
}

/** What the team knows about each channel and the work, and which strategies to compare. Every answer may stay empty: the result then says what is missing. */
export function StrategyForm({
  document: d,
  rules,
  draft,
  busy,
  onChange,
  onCompare,
}: {
  /** The last answer: it knows the channels, their installations and the release that would carry the fix. */
  document: PatchComparisonDocument;
  rules: Rules | null;
  draft: Draft;
  busy: boolean;
  onChange: (draft: Draft) => void;
  onCompare: () => void;
}) {
  const { t, tn } = useI18n();
  const set = (next: Partial<Draft>) => onChange({ ...draft, ...next });
  const of = (name: string) => draft.branches[name] ?? emptyBranch;
  const setBranch = (name: string, next: Partial<BranchDraft>) => set({ branches: { ...draft.branches, [name]: { ...of(name), ...next } } });
  const lts = draft.lts ?? d.branches.find((b) => b.lts)?.name ?? '';
  const newest = draft.newest ?? d.branches.find((b) => b.newest)?.name ?? '';
  const hoursGiven =
    Object.values(draft.costs).some((h) => h.from || h.to) || Object.values(draft.branches).some((b) => Object.values(b.hours).some((h) => h.from || h.to));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    onCompare();
  };

  return (
    <form className="form" onSubmit={submit}>
      <h3>{t('strategy.branches')}</h3>
      <p className="hint">{t('strategy.branchesLead')}</p>
      {d.branches.map((b) => (
        <BranchFields
          key={b.name}
          branch={{ ...b, newest: b.name === newest }}
          branches={d.branches}
          rules={rules}
          draft={of(b.name)}
          onChange={(next) => setBranch(b.name, next)}
        />
      ))}

      <h3>{t('strategy.costs')}</h3>
      <p className="hint">{t('strategy.costsLead')}</p>
      <div className="form-row form-row--even">
        {costHours.map((k) => (
          <HoursField key={k} label={t(`strategy.cost.${k}`)} value={draft.costs[k]} onChange={(h) => set({ costs: { ...draft.costs, [k]: h } })} />
        ))}
      </div>
      <label className="field">
        <span>{t('strategy.source')}</span>
        <input value={draft.source} onChange={(e) => set({ source: e.target.value })} maxLength={200} required={hoursGiven} />
        <span className="hint">{t('strategy.sourceHint')}</span>
      </label>

      <h3>{t('strategy.capacity')}</h3>
      <p className="hint">{t('strategy.capacityLead')}</p>
      <div className="form-row form-row--even">
        {teams.map((k) => (
          <label key={k} className="field">
            <span>{t(`strategy.team.${k}`)}</span>
            <input
              type="number"
              min={0}
              step="any"
              inputMode="decimal"
              value={draft.capacity[k]}
              onChange={(e) => set({ capacity: { ...draft.capacity, [k]: e.target.value } })}
            />
          </label>
        ))}
      </div>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('strategy.startsOn')}</span>
          <input type="date" value={draft.startsOn} onChange={(e) => set({ startsOn: e.target.value })} required />
        </label>
        <label className="field">
          <span>{t('strategy.deadlineField')}</span>
          <input type="date" value={draft.deadline} min={draft.startsOn} onChange={(e) => set({ deadline: e.target.value })} />
        </label>
        <label className="field">
          <span>{t('strategy.limit')}</span>
          <input type="number" min={0} max={100} value={draft.limit} onChange={(e) => set({ limit: e.target.value })} required />
        </label>
      </div>

      <h3>{t('strategy.which')}</h3>
      <p className="hint">{t(draft.own.length > 0 ? 'strategy.whichOwn' : 'strategy.whichLead')}</p>
      {d.branches.length > 1 && (
        <label className="field field--narrow">
          <span>{t('strategy.newestField')}</span>
          <select value={newest} onChange={(e) => set({ newest: e.target.value })}>
            {d.branches.map((b) => (
              <option key={b.name} value={b.name}>
                {b.name}
              </option>
            ))}
          </select>
          <span className="hint">{t('strategy.newestHint')}</span>
        </label>
      )}
      {draft.own.length === 0 && d.branches.length > 1 && (
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('strategy.lts')}</span>
            <select value={lts} onChange={(e) => set({ lts: e.target.value })}>
              <option value="">{t('strategy.noLts')}</option>
              {d.branches.map((b) => (
                <option key={b.name} value={b.name}>
                  {b.name}
                </option>
              ))}
            </select>
          </label>
          <fieldset className="roles">
            <legend>{t('strategy.backports')}</legend>
            {d.branches.map((b) => (
              <label key={b.name} className="check">
                <input
                  type="checkbox"
                  checked={draft.backports.includes(b.name)}
                  onChange={(e) => set({ backports: e.target.checked ? [...draft.backports, b.name] : draft.backports.filter((x) => x !== b.name) })}
                />
                <span className="mono">{b.name}</span>
              </label>
            ))}
          </fieldset>
        </div>
      )}
      {draft.own.map((s) => (
        <OwnFields
          key={s.row}
          strategy={s}
          branches={d.branches}
          onChange={(next) => set({ own: draft.own.map((x) => (x.row === s.row ? next : x)) })}
          onRemove={() => set({ own: draft.own.filter((x) => x.row !== s.row) })}
        />
      ))}
      {draft.own.length < maxOwn && (
        <div>
          <button
            type="button"
            className="button-secondary"
            onClick={() =>
              set({
                own: [
                  ...draft.own,
                  {
                    row: draft.own.reduce((n, x) => Math.max(n, x.row + 1), 0),
                    name: '',
                    plans: Object.fromEntries(d.branches.map((b) => [b.name, { action: 'fix_here' as const, moveTo: null, reason: null }])),
                  },
                ],
              })
            }
          >
            {t('strategy.addOwn')}
          </button>
        </div>
      )}
      <label className="field">
        <span>{t('strategy.titleField')}</span>
        <input value={draft.title} onChange={(e) => set({ title: e.target.value })} maxLength={200} />
      </label>
      <div className="actions-row actions-row--middle">
        <button type="submit" className="button-primary" disabled={busy}>
          {t('strategy.compare')}
        </button>
        <span className="hint">{tn('strategy.scopeShort', d.scope.installations)}</span>
      </div>
    </form>
  );
}

function BranchFields({
  branch: b,
  branches,
  rules,
  draft,
  onChange,
}: {
  branch: PatchBranch;
  branches: PatchBranch[];
  rules: Rules | null;
  draft: BranchDraft;
  onChange: (next: Partial<BranchDraft>) => void;
}) {
  const { t, tn, formatDate } = useI18n();
  // A registered release that has the fix needs no work any more; only keeping an older channel does.
  const ready = b.target !== null && !b.target.planned;
  const facts = [
    b.newest && t('strategy.newest'),
    b.releases.length === 0 && t('strategy.noReleases'),
    !b.supported && t('strategy.unsupported'),
    b.supported && b.supportUntil && t('strategy.supportedUntil').replace('{date}', formatDate(new Date(b.supportUntil))),
    tn('strategy.branchInstallations', b.installations),
  ].filter((x): x is string => !!x);
  const hours = (k: (typeof branchHours)[number]) => (
    <HoursField key={k} label={t(`strategy.branch.${k}`)} value={draft.hours[k]} onChange={(h) => onChange({ hours: { ...draft.hours, [k]: h } })} />
  );
  const months = (
    <label className="field">
      <span>{t('strategy.months')}</span>
      <input type="number" min={0} max={240} value={draft.months} onChange={(e) => onChange({ months: e.target.value })} />
    </label>
  );
  return (
    <fieldset className="roles roles--block">
      <legend className="mono">{b.name}</legend>
      <p className="hint">{facts.join(' ')}</p>
      {ready && b.target && <p>{t('strategy.hasFix').replace('{version}', b.target.label)}</p>}
      {ready && !b.newest && (
        <div className="form-row form-row--even">
          {hours('maintenance')}
          {months}
        </div>
      )}
      {!ready && b.releases.length > 0 && (
        <>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('strategy.canFix')}</span>
              <select value={draft.fix} onChange={(e) => onChange({ fix: e.target.value as BranchDraft['fix'] })}>
                {fixes.map((f) => (
                  <option key={f} value={f}>
                    {t(`strategy.fix.${f}`)}
                  </option>
                ))}
              </select>
            </label>
            {draft.fix === 'not_possible' ? (
              <label className="field">
                <span>{t('strategy.fixNote')}</span>
                <input value={draft.fixNote} onChange={(e) => onChange({ fixNote: e.target.value })} maxLength={1000} />
              </label>
            ) : (
              <label className="field">
                <span>{t('strategy.plannedLabel')}</span>
                <input
                  className="mono"
                  value={draft.label}
                  placeholder={b.target?.label}
                  onChange={(e) => onChange({ label: e.target.value })}
                  maxLength={100}
                />
                {b.target?.basedOn && <span className="hint">{t('strategy.basedOn').replace('{version}', b.target.basedOn.versionLabel)}</span>}
              </label>
            )}
          </div>
          {draft.fix !== 'not_possible' && b.target?.basedOn && rules && (
            <PlannedRules based={b.target.basedOn} branches={branches} rules={rules} draft={draft} onChange={onChange} />
          )}
          {draft.fix !== 'not_possible' && (
            <div className="form-row form-row--even">
              {branchHours.filter((k) => k !== 'maintenance' || !b.newest).map(hours)}
              {!b.newest && months}
            </div>
          )}
        </>
      )}
    </fieldset>
  );
}

function OwnFields({
  strategy: s,
  branches,
  onChange,
  onRemove,
}: {
  strategy: OwnStrategy;
  branches: PatchBranch[];
  onChange: (next: OwnStrategy) => void;
  onRemove: () => void;
}) {
  const { t } = useI18n();
  const fixed = branches.filter((b) => s.plans[b.name]?.action === 'fix_here').map((b) => b.name);
  return (
    <fieldset className="roles roles--block">
      <legend>{t('strategy.own')}</legend>
      <label className="field">
        <span>{t('strategy.ownName')}</span>
        <input value={s.name} onChange={(e) => onChange({ ...s, name: e.target.value })} maxLength={120} required />
      </label>
      {branches.map((b) => {
        const p = s.plans[b.name] ?? { action: 'fix_here' as const, moveTo: null, reason: null };
        const put = (next: Partial<typeof p>) => onChange({ ...s, plans: { ...s.plans, [b.name]: { ...p, ...next } } });
        return (
          <div key={b.name} className="form-row form-row--even">
            <label className="field">
              <span>{t('strategy.inChannel').replace('{channel}', b.name)}</span>
              <select value={p.action ?? ''} onChange={(e) => put({ action: e.target.value as NonNullable<typeof p.action>, moveTo: null, reason: null })}>
                {(['fix_here', 'move_to', 'not_covered'] as const).map((a) => (
                  <option key={a} value={a}>
                    {t(`strategy.choose.${a}`)}
                  </option>
                ))}
              </select>
            </label>
            {p.action === 'move_to' && (
              <label className="field">
                <span>{t('strategy.moveTo')}</span>
                <select value={p.moveTo ?? ''} onChange={(e) => put({ moveTo: e.target.value })} required>
                  <option value="">{t('upgradePolicy.chooseChannel')}</option>
                  {fixed
                    .filter((x) => x !== b.name)
                    .map((x) => (
                      <option key={x} value={x}>
                        {x}
                      </option>
                    ))}
                </select>
              </label>
            )}
            {p.action === 'not_covered' && (
              <label className="field">
                <span>{t('strategy.reasonField')}</span>
                <input value={p.reason ?? ''} onChange={(e) => put({ reason: e.target.value })} maxLength={1000} required />
              </label>
            )}
          </div>
        );
      })}
      <div>
        <button type="button" className="button-quiet" onClick={onRemove}>
          {t('strategy.removeOwn')}
        </button>
      </div>
    </fieldset>
  );
}

/** A release that does not exist yet takes over the requirements and the transitions of the one it is based on. A person may say otherwise (docs/116 §4). */
function PlannedRules({
  based,
  branches,
  rules,
  draft,
  onChange,
}: {
  based: ReleaseName;
  branches: PatchBranch[];
  rules: Rules;
  draft: BranchDraft;
  onChange: (next: Partial<BranchDraft>) => void;
}) {
  const { t } = useI18n();
  const { needs, updatesFrom } = draft;
  // A release can belong to several channels.
  const releases = [...new Map(branches.flatMap((b) => b.releases).map((r) => [r.id, r])).values()];
  return (
    <>
      <label className="check">
        <input
          type="checkbox"
          checked={needs !== null}
          onChange={(e) => {
            const like = rules.policy.releases.find((r) => r.releaseId === based.id);
            onChange({ needs: e.target.checked ? { list: needDrafts(like?.needs ?? []), complete: like?.complete ?? false } : null });
          }}
        />
        <span>{t('strategy.ownNeeds').replace('{version}', based.versionLabel)}</span>
      </label>
      {needs && (
        <>
          <NeedsFields components={rules.components} needs={needs.list} onChange={(list) => onChange({ needs: { ...needs, list } })} />
          <label className="check">
            <input type="checkbox" checked={needs.complete} onChange={(e) => onChange({ needs: { ...needs, complete: e.target.checked } })} />
            <span>{t(needs.list.length === 0 ? 'upgradePolicy.completeEmpty' : 'upgradePolicy.completeCheck')}</span>
          </label>
        </>
      )}
      <label className="check">
        <input
          type="checkbox"
          checked={updatesFrom !== null}
          onChange={(e) => {
            const known = rules.policy.transitions.filter((x) => x.toReleaseId === based.id && x.rule === 'allowed').map((x) => x.fromReleaseId);
            onChange({ updatesFrom: e.target.checked ? [...new Set([based.id, ...known])] : null });
          }}
        />
        <span>{t('strategy.ownUpdates')}</span>
      </label>
      {updatesFrom && (
        <fieldset className="roles">
          <legend>{t('strategy.updatesFrom')}</legend>
          {releases.map((r) => (
            <label key={r.id} className="check">
              <input
                type="checkbox"
                checked={updatesFrom.includes(r.id)}
                onChange={(e) => onChange({ updatesFrom: e.target.checked ? [...updatesFrom, r.id] : updatesFrom.filter((x) => x !== r.id) })}
              />
              <span className="mono">{r.versionLabel}</span>
            </label>
          ))}
        </fieldset>
      )}
    </>
  );
}
