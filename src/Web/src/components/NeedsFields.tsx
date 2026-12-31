// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ComponentRangeInput, EnvironmentComponent } from '../api/environment';
import type { UpgradeNeedInput, UpgradePolicyNeed } from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { emptyRange, RangeFields, rangeDraft, rangeInput, type RangeDraft } from './ComponentRanges';

/** What a release needs from the environment, while somebody writes it. */
export interface NeedDraft {
  row: number;
  role: string;
  anyOf: RangeDraft[];
}

const maxNeeds = 30;
const maxAlternatives = 10;

export const needDrafts = (needs: UpgradePolicyNeed[], from = 0): NeedDraft[] =>
  needs.map((n, k) => ({
    row: from + k,
    role: n.role ?? '',
    anyOf: n.anyOf.map((a) => rangeDraft({ componentId: '', key: a.componentKey, name: a.componentName, from: a.from, below: a.below, versions: a.versions })),
  }));

/** The same from a question that was asked before. */
export const needDraftsOf = (needs: (UpgradeNeedInput | null)[]): NeedDraft[] =>
  needDrafts(
    needs
      .filter((n) => n !== null)
      .map((n) => ({
        role: n.role ?? null,
        anyOf: (n.anyOf ?? []).map((a) => ({
          componentKey: a.componentKey ?? '',
          componentName: a.componentKey ?? '',
          from: a.from ?? null,
          below: a.below ?? null,
          versions: a.versions ?? null,
        })),
      })),
  );

export const needInputs = (needs: NeedDraft[]): { role: string | null; anyOf: ComponentRangeInput[] }[] =>
  needs.map((n) => ({ role: n.role.trim() || null, anyOf: n.anyOf.map(rangeInput) }));

export const nextRow = (needs: NeedDraft[]) => needs.reduce((n, x) => Math.max(n, x.row + 1), 0);

/** Requirements one under another, each with its alternatives and the role of a server. */
export function NeedsFields({
  components,
  needs,
  onChange,
}: {
  components: EnvironmentComponent[];
  needs: NeedDraft[];
  onChange: (needs: NeedDraft[]) => void;
}) {
  const { t } = useI18n();
  const change = (row: number, next: Partial<NeedDraft>) => onChange(needs.map((n) => (n.row === row ? { ...n, ...next } : n)));
  return (
    <>
      {components.length === 0 && (
        <p className="hint">
          {t('env.noDictionary')} <Link href="/settings/environment">{t('env.openSettings')}</Link>
        </p>
      )}
      {needs.map((n, k) => (
        <fieldset key={n.row} className="roles roles--block">
          <legend>{t('upgradePolicy.need').replace('{n}', String(k + 1))}</legend>
          {n.anyOf.map((d, a) => (
            <div key={a}>
              {a > 0 && <p className="hint">{t('upgradePolicy.orElse')}</p>}
              <div className="form-inline">
                <RangeFields components={components} draft={d} onChange={(next) => change(n.row, { anyOf: n.anyOf.map((x, m) => (m === a ? next : x)) })} />
                {n.anyOf.length > 1 && (
                  <button type="button" className="button-quiet" onClick={() => change(n.row, { anyOf: n.anyOf.filter((_, m) => m !== a) })}>
                    {t('upgradePolicy.removeAlternative')}
                  </button>
                )}
              </div>
            </div>
          ))}
          <label className="field field--narrow">
            <span>{t('upgradePolicy.role')}</span>
            <input value={n.role} onChange={(e) => change(n.row, { role: e.target.value })} maxLength={64} />
            <span className="hint">{t('upgradePolicy.roleHint')}</span>
          </label>
          <div className="actions-row">
            {n.anyOf.length < maxAlternatives && (
              <button type="button" className="button-quiet" onClick={() => change(n.row, { anyOf: [...n.anyOf, emptyRange] })}>
                {t('upgradePolicy.addAlternative')}
              </button>
            )}
            <button type="button" className="button-quiet" onClick={() => onChange(needs.filter((x) => x.row !== n.row))}>
              {t('upgradePolicy.removeNeed')}
            </button>
          </div>
        </fieldset>
      ))}
      {components.length > 0 && needs.length < maxNeeds && (
        <div>
          <button type="button" className="button-secondary" onClick={() => onChange([...needs, { row: nextRow(needs), role: '', anyOf: [emptyRange] }])}>
            {t('upgradePolicy.addNeed')}
          </button>
        </div>
      )}
    </>
  );
}
