// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Release } from '../api/products';
import { useI18n } from '../i18n/I18nProvider';
import { Pick as PickOne } from './PickField';

/** The release somebody wants to get to. One after its end of support needs a word of consent, asked for only when it is needed. */
export function TargetRelease({
  releases,
  value,
  allowUnsupported,
  refused,
  onChange,
}: {
  releases: Release[];
  value: string;
  allowUnsupported: boolean;
  /** The server said that support of this release has ended. */
  refused: boolean;
  onChange: (change: { target: string; allowUnsupported: boolean }) => void;
}) {
  const { t } = useI18n();
  return (
    <>
      <label className="field">
        <span>{t('upgrade.target')}</span>
        <PickOne
          value={value}
          all={t('upgrade.chooseTarget')}
          options={releases.map((r) => ({ value: r.id, label: r.versionLabel, hint: r.releaseExternalId }))}
          onChange={(target) => onChange({ target, allowUnsupported: false })}
        />
      </label>
      {(refused || allowUnsupported) && value && (
        <div className="form-inline__full">
          {!allowUnsupported && (
            <p className="notice" role="alert">
              {t('upgrade.targetEnded')}
            </p>
          )}
          <label className="check">
            <input type="checkbox" checked={allowUnsupported} onChange={(e) => onChange({ target: value, allowUnsupported: e.target.checked })} />
            <span>{t('upgrade.allowUnsupported')}</span>
          </label>
        </div>
      )}
    </>
  );
}
