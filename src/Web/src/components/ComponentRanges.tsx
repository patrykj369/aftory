// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ComponentRange, ComponentRangeInput, EnvironmentComponent } from '../api/environment';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Pick as PickOne } from './PickField';

type Words = (key: MessageKey) => string;

/** "PostgreSQL from 14, below 15.4": a rule about the environment in words, the same everywhere. */
export function rangeText(r: Pick<ComponentRange, 'name' | 'from' | 'below' | 'versions'>, t: Words): string {
  const key: MessageKey =
    r.versions && r.versions.length > 0
      ? 'range.list'
      : r.from && r.below
        ? 'range.between'
        : r.from
          ? 'range.fromOnly'
          : r.below
            ? 'range.belowOnly'
            : 'range.any';
  return t(key)
    .replace('{name}', r.name)
    .replace('{from}', r.from ?? '')
    .replace('{below}', r.below ?? '')
    .replace('{versions}', r.versions?.join(', ') ?? '');
}

/** A rule while somebody writes it. */
export interface RangeDraft {
  componentKey: string;
  mode: 'between' | 'list';
  from: string;
  below: string;
  versions: string;
}

export const emptyRange: RangeDraft = { componentKey: '', mode: 'between', from: '', below: '', versions: '' };

export const rangeDraft = (r: ComponentRange): RangeDraft => ({
  componentKey: r.key,
  mode: r.versions && r.versions.length > 0 ? 'list' : 'between',
  from: r.from ?? '',
  below: r.below ?? '',
  versions: r.versions?.join(', ') ?? '',
});

const listOf = (text: string) =>
  text
    .split(/[,\n]/)
    .map((v) => v.trim())
    .filter(Boolean);

export const rangeInput = (d: RangeDraft): ComponentRangeInput =>
  d.mode === 'list'
    ? { componentKey: d.componentKey, versions: listOf(d.versions) }
    : { componentKey: d.componentKey, from: d.from.trim() || null, below: d.below.trim() || null };

/** The fields of one rule. A component whose versions have no order takes only a list. */
export function RangeFields({ components, draft, onChange }: { components: EnvironmentComponent[]; draft: RangeDraft; onChange: (draft: RangeDraft) => void }) {
  const { t } = useI18n();
  const listed = components.find((c) => c.key === draft.componentKey)?.comparison === 'listed';
  const mode = listed ? 'list' : draft.mode;
  return (
    <>
      <label className="field">
        <span>{t('range.component')}</span>
        <PickOne
          value={draft.componentKey}
          required
          all={t('range.choose')}
          options={components.map((c) => ({ value: c.key, label: c.name }))}
          onChange={(componentKey) =>
            onChange({ ...draft, componentKey, mode: components.find((c) => c.key === componentKey)?.comparison === 'listed' ? 'list' : draft.mode })
          }
        />
      </label>
      <label className="field field--narrow">
        <span>{t('range.mode')}</span>
        <select value={mode} disabled={listed} onChange={(e) => onChange({ ...draft, mode: e.target.value as RangeDraft['mode'] })}>
          <option value="between">{t('range.mode.between')}</option>
          <option value="list">{t('range.mode.list')}</option>
        </select>
      </label>
      {mode === 'list' ? (
        <label className="field">
          <span>{t('range.versions')}</span>
          <input className="mono" value={draft.versions} onChange={(e) => onChange({ ...draft, versions: e.target.value })} autoComplete="off" required />
        </label>
      ) : (
        <>
          <label className="field field--narrow">
            <span>{t('range.from')}</span>
            <input
              className="mono"
              value={draft.from}
              onChange={(e) => onChange({ ...draft, from: e.target.value })}
              maxLength={100}
              autoComplete="off"
              required={!draft.below.trim()}
            />
          </label>
          <label className="field field--narrow">
            <span>{t('range.below')}</span>
            <input
              className="mono"
              value={draft.below}
              onChange={(e) => onChange({ ...draft, below: e.target.value })}
              maxLength={100}
              autoComplete="off"
              required={!draft.from.trim()}
            />
          </label>
        </>
      )}
    </>
  );
}
