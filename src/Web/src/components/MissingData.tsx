// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';
import type { Installation } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

/**
 * What nobody has entered about an installation yet and what that costs (PSCP-162). The records are filled in bit by bit, so
 * a gap is said out loud instead of refused at the start. Null when nothing is missing.
 */
export function MissingData({ installation, onAddOwner, title }: { installation: Installation; onAddOwner?: () => void; title?: ReactNode }) {
  const { t } = useI18n();
  const servers = `/installations/new?installationId=${installation.id}`;
  const gaps: { key: 'servers' | 'list' | 'owner'; action: ReactNode }[] = [];
  if (installation.nodesInScope === 0) gaps.push({ key: 'servers', action: <Link href={servers}>{t('base.addNode')}</Link> });
  else if (installation.topology.state !== 'confirmed') gaps.push({ key: 'list', action: <Link href={servers}>{t('gaps.listAction')}</Link> });
  if (!installation.processOwnerRef)
    gaps.push({
      key: 'owner',
      action: onAddOwner && (
        <button type="button" className="link-button" onClick={onAddOwner}>
          {t('gaps.ownerAction')}
        </button>
      ),
    });
  if (gaps.length === 0) return null;
  return (
    <div className="missing-data">
      {title ?? <h3>{t('gaps.title')}</h3>}
      <ul>
        {gaps.map((g) => (
          <li key={g.key}>
            {t(`gaps.${g.key}`)} {g.action}
          </li>
        ))}
      </ul>
    </div>
  );
}
