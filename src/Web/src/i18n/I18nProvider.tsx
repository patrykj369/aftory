// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';
import { I18nCore, type Locale } from './core';
import { messages } from './messages';

export { useI18n } from './core';

export function I18nProvider({ children, initialLocale }: { children: ReactNode; initialLocale?: Locale }) {
  return (
    <I18nCore catalog={messages} initialLocale={initialLocale}>
      {children}
    </I18nCore>
  );
}
