// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { I18nProvider } from '../i18n/I18nProvider';
import { MeasurementUse, PipelineUse } from './SourceDetail';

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

describe('MeasurementUse', () => {
  it('measures once on the server and sends the file separately, with no credential on the command line', () => {
    render(
      <I18nProvider initialLocale="en">
        <MeasurementUse />
      </I18nProvider>,
    );
    const commands = screen.getByLabelText('aftory-measure and aftory-emit commands').textContent ?? '';
    expect(commands.split('\n').filter(Boolean).map((l) => l.split(' ').slice(0, 2).join(' '))).toEqual(['aftory-measure --installation', 'aftory-emit event']);
    expect(commands).not.toMatch(/token/i);
    expect(screen.getByText(/no event is written/)).toBeTruthy();
    expect(screen.getByText(/needs review/)).toBeTruthy();
  });
});
