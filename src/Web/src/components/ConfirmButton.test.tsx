// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { I18nProvider } from '../i18n/I18nProvider';
import { ConfirmButton } from './ConfirmButton';
import { FilterSelect, ListTools, SearchField } from './ListTools';

afterEach(cleanup);

it('asks before it acts, starts on the harmless answer and acts once', () => {
  const act = vi.fn();
  render(
    <I18nProvider initialLocale="en">
      <ConfirmButton label="Remove" question="Remove the team “PSIRT”?" consequence="Two products stay without a team." onConfirm={act} />
    </I18nProvider>,
  );
  fireEvent.click(screen.getByRole('button', { name: 'Remove' }));
  expect(act).not.toHaveBeenCalled();
  expect(screen.getByRole('group', { name: 'Remove the team “PSIRT”?' }).textContent).toContain('Two products stay without a team.');
  expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Cancel' }));
  fireEvent.keyDown(document.activeElement as Element, { key: 'Escape' });
  expect(screen.queryByRole('group')).toBeNull();
  expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Remove' }));

  fireEvent.click(screen.getByRole('button', { name: 'Remove' }));
  fireEvent.click(screen.getByRole('button', { name: 'Remove' }));
  expect(act).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole('group')).toBeNull();
});

it('folds filters behind one button that says how many are set, and leaves the search out', () => {
  const choice = (value: string) => <FilterSelect label={`f${value}`} all="All" value={value} options={[{ value: 'a', label: 'A' }]} onChange={vi.fn()} />;
  render(
    <I18nProvider initialLocale="en">
      <ListTools>
        <SearchField label="Name" value="" onChange={vi.fn()} />
        {choice('a')}
        {choice('')}
      </ListTools>
    </I18nProvider>,
  );
  const button = screen.getByRole('button', { name: /Filters/ });
  expect(button.textContent).toBe('Filters1');
  expect(button.getAttribute('aria-expanded')).toBe('false');
  const folded = document.getElementById(button.getAttribute('aria-controls') ?? '');
  expect(folded?.contains(screen.getByRole('searchbox'))).toBe(false);
  expect(folded?.contains(screen.getByRole('combobox', { name: 'fa' }))).toBe(true);
  fireEvent.click(button);
  expect(button.getAttribute('aria-expanded')).toBe('true');
});
