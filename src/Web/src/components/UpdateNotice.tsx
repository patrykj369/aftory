// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// After an upgrade, administrators see which version now runs until they dismiss it (PSCP-081). Whether to show it is
// the server's answer (notice); the panel only displays it.
import { useEffect, useState } from 'react';
import * as systemApi from '../api/system';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

export type UpdateNoticeApi = Pick<typeof systemApi, 'fetchReleaseNotes' | 'markReleaseNotesSeen'>;

export function UpdateNotice({ client = systemApi }: { client?: UpdateNoticeApi }) {
  const { t, locale, formatDateTime } = useI18n();
  const [notes, setNotes] = useState<systemApi.ReleaseNotes | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    // A notice that cannot be loaded is simply not shown: it never blocks the work.
    client.fetchReleaseNotes(locale, controller.signal).then(setNotes, () => undefined);
    return () => controller.abort();
  }, [client, locale]);

  if (!notes?.notice) return null;
  const installed = notes.installed[0];

  const dismiss = async () => {
    setFailed(false);
    try {
      await client.markReleaseNotesSeen();
      setNotes({ ...notes, notice: false, seenVersion: notes.version });
    } catch {
      setFailed(true);
    }
  };

  return (
    <aside className="update-notice" aria-labelledby="update-notice-title">
      <p id="update-notice-title">
        <strong>{t('update.title').replace('{version}', notes.version)}</strong>
        {installed && (
          <span className="hint">
            {' '}
            · {t('update.when')} <time dateTime={installed.installedAt}>{formatDateTime(new Date(installed.installedAt))}</time>
          </span>
        )}
      </p>
      <div className="actions-row">
        <Link className="button-secondary" href="/about">
          {t('update.read')}
        </Link>
        <button type="button" className="button-quiet" onClick={() => void dismiss()}>
          {t('update.dismiss')}
        </button>
      </div>
      {failed && (
        <p className="notice" role="alert">
          {t('members.actionFailed')}
        </p>
      )}
    </aside>
  );
}
