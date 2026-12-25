// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { LinkedVulnerability } from '../api/vulnerabilities';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

/**
 * The same or a related vulnerability under another identifier (PSCP-120). Without a person's confirmation Aftory keeps the
 * records apart (FR-030); this says so before someone assesses the same thing twice, or takes a missing decision for a lost
 * one. Confirmed identifiers are counted together (PSCP-121) and named apart from the ones a source only links.
 */
export function LinkedIdentifiers({ linked, brief = false }: { linked: LinkedVulnerability[] | undefined; brief?: boolean }) {
  const { t } = useI18n();
  if (!linked || linked.length === 0) return null;
  const names = (some: LinkedVulnerability[]) =>
    some.map((l, i) => (
      <span key={l.vulnerabilityId}>
        {i > 0 && ', '}
        <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(l.vulnerabilityId)}`} className="mono">
          {l.vulnerabilityId}
        </Link>
        {!l.confirmed && l.assessedReleases > 0 && ` (${t('linked.assessed').replace('{count}', String(l.assessedReleases))})`}
      </span>
    ));
  const joined = linked.filter((l) => l.confirmed);
  const suggested = linked.filter((l) => !l.confirmed);
  if (brief) {
    return (
      <>
        {joined.length > 0 && (
          <span className="hint observation__sub">
            {t('identity.brief')} {names(joined)}
          </span>
        )}
        {suggested.length > 0 && (
          <span className="hint observation__sub">
            {t('linked.brief')} {names(suggested)}
          </span>
        )}
      </>
    );
  }
  return (
    <>
      {joined.length > 0 && (
        <p>
          {t('identity.together')} {names(joined)}.
        </p>
      )}
      {suggested.length > 0 && (
        <p className="notice">
          {t('linked.text')} {names(suggested)}. {t('linked.apart')}
        </p>
      )}
    </>
  );
}
