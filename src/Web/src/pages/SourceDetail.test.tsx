// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { I18nProvider } from '../i18n/I18nProvider';
import { PipelineUse } from './SourceDetail';

afterEach(cleanup);

describe('PipelineUse', () => {
  it('shows the four emitter steps and says a deployment is not runtime evidence', () => {
    render(
      <I18nProvider initialLocale="pl">
        <PipelineUse />
      </I18nProvider>,
    );
    const commands = screen.getByLabelText('Polecenia aftory-emit').textContent ?? '';
    expect(commands.split('\n').filter(Boolean).map((l) => l.split(' ')[1])).toEqual(['manifest', 'release', 'sbom', 'deployment']);
    expect(commands).not.toMatch(/token/i);
    expect(screen.getByText(/Nie pokazuje, co działa/)).toBeTruthy();
  });
});
