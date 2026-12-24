// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import { sees, settings } from '../navigation';
import { Link } from '../router';

/** Everything that is set up once and rarely changed, on one page (PSCP-130). Shows only what the role may open. */
export function Settings({ tenant }: { tenant: Membership }) {
  const { t } = useI18n();
  return (
    <>
      <header className="page-header">
        <h1>{t('nav.settings')}</h1>
      </header>
      {settings.map((g) => {
        const entries = g.entries.filter((e) => sees(tenant, e));
        if (entries.length === 0) return null;
        return (
          <section key={g.key} className="panel" aria-labelledby={g.key}>
            <h2 id={g.key}>{t(g.key)}</h2>
            <ul className="settings-list">
              {entries.map((e) => (
                <li key={e.key}>
                  <Link href={e.href}>{t(e.key)}</Link>
                  <span className="hint">{t(e.hint)}</span>
                </li>
              ))}
            </ul>
          </section>
        );
      })}
    </>
  );
}
