// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useI18n } from '../i18n/I18nProvider';
import { setTheme, themes, useTheme } from '../theme';

/** One press between light and dark, in the top bar (PSCP-138). The button says what it will do. */
export function ThemeButton() {
  const { t } = useI18n();
  const { light } = useTheme();
  const label = t(light ? 'theme.toDark' : 'theme.toLight');
  return (
    <button type="button" className="theme-button" aria-label={label} title={label} onClick={() => setTheme(light ? 'dark' : 'light')}>
      <svg
        viewBox="0 0 24 24"
        width="18"
        height="18"
        aria-hidden="true"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.9"
        strokeLinecap="round"
        strokeLinejoin="round"
      >
        {light ? (
          <path d="M20 14.2A8.2 8.2 0 1 1 9.8 4a6.6 6.6 0 0 0 10.2 10.2z" />
        ) : (
          <>
            <circle cx="12" cy="12" r="4" />
            <path d="M12 2.8v2M12 19.2v2M2.8 12h2M19.2 12h2M5.5 5.5l1.4 1.4M17.1 17.1l1.4 1.4M18.5 5.5l-1.4 1.4M6.9 17.1l-1.4 1.4" />
          </>
        )}
      </svg>
    </button>
  );
}

/** All three choices, in the account menu: as the system, light, dark. */
export function ThemeChoice() {
  const { t } = useI18n();
  const { theme } = useTheme();
  return (
    <div className="lang" role="group" aria-label={t('theme.title')}>
      {themes.map((x) => (
        <button key={x} type="button" className="lang-option" aria-pressed={theme === x} onClick={() => setTheme(x)}>
          {t(`theme.${x}`)}
        </button>
      ))}
    </div>
  );
}
