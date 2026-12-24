// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AfiFigure } from '../components/Brand';
import { Gate } from '../components/Gate';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

export function SignIn({ failed, onSignIn }: { failed: boolean; onSignIn: () => void }) {
  const { t } = useI18n();
  return (
    <Gate title={t('signin.title')}>
      <p className="lead">{t('signin.body')}</p>
      {failed && (
        <p className="notice" role="alert">
          {t('signin.failed')}
        </p>
      )}
      <button type="button" className="button-primary" onClick={onSignIn}>
        {t('signin.button')}
      </button>
    </Gate>
  );
}

export function SessionProblem({ onRetry }: { onRetry: () => void }) {
  const { t } = useI18n();
  return (
    <Gate title="Aftory">
      <p className="notice" role="alert">
        {t('session.error')}
      </p>
      <button type="button" className="button-secondary" onClick={onRetry}>
        {t('session.retry')}
      </button>
    </Gate>
  );
}

export function NoOrganisation() {
  const { t } = useI18n();
  return (
    <section className="empty" aria-labelledby="noorg-title">
      <span className="empty__afi">
        <AfiFigure />
      </span>
      <div>
        <h1 id="noorg-title" className="h2">
          {t('noorg.title')}
        </h1>
        <p>{t('noorg.body')}</p>
      </div>
    </section>
  );
}

/** An address that is no page, or one this person's role does not open: said plainly instead of showing the overview. */
export function PageMissing() {
  const { t } = useI18n();
  return (
    <section className="empty" aria-labelledby="missing-title">
      <span className="empty__afi">
        <AfiFigure />
      </span>
      <div>
        <h1 id="missing-title" className="h2">
          {t('missing.title')}
        </h1>
        <p>{t('missing.body')}</p>
        <p>
          <Link href="/">{t('missing.home')}</Link>
        </p>
      </div>
    </section>
  );
}
