// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { I18nProvider } from '../i18n/I18nProvider';
import { CollectorUse, MeasurementUse, PipelineUse } from './SourceDetail';

afterEach(cleanup);

describe('PipelineUse', () => {
  it('shows the four emitter steps and says a deployment is not runtime evidence', () => {
    render(
      <I18nProvider initialLocale="pl">
        <PipelineUse />
      </I18nProvider>,
    );
    const commands = screen.getByLabelText('Polecenia aftory-emit').textContent ?? '';
    expect(
      commands
        .split('\n')
        .filter(Boolean)
        .map((l) => l.split(' ')[1]),
    ).toEqual(['manifest', 'release', 'sbom', 'deployment']);
    expect(commands).not.toMatch(/token/i);
    expect(screen.getByText(/Potwierdza je dopiero pomiar działającej wersji/)).toBeTruthy();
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
    expect(
      commands
        .split('\n')
        .filter(Boolean)
        .map((l) => l.split(' ').slice(0, 2).join(' ')),
    ).toEqual(['aftory-measure --installation', 'aftory-emit event']);
    expect(commands).not.toMatch(/token/i);
    expect(screen.getByText(/no event is written/)).toBeTruthy();
    expect(screen.getByText(/needs review/)).toBeTruthy();
  });
});
describe('CollectorUse', () => {
  it('shows one language at a time with the address of this Aftory and the method to allow first', () => {
    render(
      <I18nProvider initialLocale="en">
        <CollectorUse />
      </I18nProvider>,
    );
    expect(screen.getByLabelText('Integration in .NET').textContent).toContain(`"Endpoint": "${window.location.origin}"`);
    expect(screen.queryByText(/evidence policy first/)).toBeNull();

    fireEvent.change(screen.getByLabelText('Language of the application'), { target: { value: 'php' } });
    expect(screen.queryByLabelText('Integration in .NET')).toBeNull();
    expect(screen.getByLabelText(/^Integration in PHP/).textContent).toContain(`'endpoint' => '${window.location.origin}'`);
    expect(screen.getByText('collector-sdk-php-v1')).toBeTruthy();
  });
});
