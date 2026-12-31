// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { TaskDraftPreview } from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { useShown } from './ShowMore';

const look = { new: 'info', exists: 'unknown', created: 'verified', not_in_campaign: 'review' } as const;

/** The tasks a plan or a decision would add to a campaign: shown first, created only after a person says so (docs/115 §9, docs/116 §8). */
export function TaskDrafts({ preview, busy, onConfirm }: { preview: TaskDraftPreview; busy: boolean; onConfirm: () => void }) {
  const { t, tn } = useI18n();
  const { shown, more } = useShown(preview.rows, preview.previewSha256);
  const created = preview.rows.some((r) => r.status === 'created');
  return (
    <div className="form">
      <p role="status">{created ? tn('drafts.created', preview.new) : preview.new > 0 ? tn('drafts.new', preview.new) : t('drafts.nothing')}</p>
      <div className="table-wrap">
        <table className="table table--stack">
          <thead>
            <tr>
              <th scope="col">{t('drafts.task')}</th>
              <th scope="col">{t('drafts.type')}</th>
              <th scope="col">{t('drafts.state')}</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((r, n) => (
              <tr key={n}>
                <td data-label={t('drafts.task')}>{r.title}</td>
                <td data-label={t('drafts.type')}>{t(`campaign.task.type.${r.type}` as MessageKey)}</td>
                <td data-label={t('drafts.state')}>
                  <span className={`tag tag--flush tag--${look[r.status]}`}>{t(`drafts.status.${r.status}`)}</span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {more}
      <div className="actions-row">
        {!created && preview.new > 0 && (
          <button type="button" className="button-primary" disabled={busy} onClick={onConfirm}>
            {t('drafts.confirm')}
          </button>
        )}
        <Link href={`/campaigns/${preview.campaignId}?tab=tasks`}>{t('drafts.openCampaign')}</Link>
      </div>
    </div>
  );
}
