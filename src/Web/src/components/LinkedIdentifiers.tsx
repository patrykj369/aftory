// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { LinkedVulnerability } from '../api/vulnerabilities';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

/**
 * The same or a related vulnerability under another identifier (PSCP-120). Aftory keeps the records apart (FR-030); this
 * says so before someone assesses the same thing twice, or takes a missing decision for a lost one.
 */
export function LinkedIdentifiers({ linked, brief = false }: { linked: LinkedVulnerability[] | undefined; brief?: boolean }) {
  const { t } = useI18n();
  if (!linked || linked.length === 0) return null;
  const names = linked.map((l, i) => (
    <span key={l.vulnerabilityId}>
      {i > 0 && ', '}
      <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(l.vulnerabilityId)}`} className="mono">
        {l.vulnerabilityId}
      </Link>
      {l.assessedReleases > 0 && ` (${t('linked.assessed').replace('{count}', String(l.assessedReleases))})`}
    </span>
  ));
  if (brief) {
    return (
      <span className="hint observation__sub">
        {t('linked.brief')} {names}
      </span>
    );
  }
  return (
    <p className="notice">
      {t('linked.text')} {names}. {t('linked.apart')}
    </p>
  );
}
