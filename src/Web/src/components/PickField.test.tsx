// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useState } from 'react';
import { everyPage } from '../api/everyPage';
import { I18nProvider } from '../i18n/I18nProvider';
import { Pick } from './PickField';
import { useShown } from './ShowMore';

afterEach(cleanup);

const customers = (n: number) => Array.from({ length: n }, (_, i) => ({ value: `c${i}`, label: `Customer ${i}`, hint: `K-${i}` }));

function Field({ n, onChange }: { n: number; onChange: (v: string) => void }) {
  const [value, setValue] = useState('');
  return (
    <I18nProvider initialLocale="en">
      <label>
        <span>Customer</span>
        <Pick
          value={value}
          all="All customers"
          options={customers(n)}
          onChange={(v) => {
            setValue(v);
            onChange(v);
          }}
        />
      </label>
    </I18nProvider>
  );
}

describe('Pick', () => {
  it('is a plain select while the list is short', () => {
    render(<Field n={50} onChange={vi.fn()} />);
    expect(screen.getByLabelText('Customer').tagName).toBe('SELECT');
    expect(screen.getAllByRole('option')).toHaveLength(51);
  });

  it('finds one of many by its name or identifier, and says how many there are', () => {
    const chosen = vi.fn();
    render(<Field n={200} onChange={chosen} />);
    const input = screen.getByRole('combobox', { name: 'Customer' }) as HTMLInputElement;
    expect(screen.queryByRole('listbox')).toBeNull();
    fireEvent.click(input);
    expect(screen.getAllByRole('option')).toHaveLength(21);
    expect(screen.getByText('Showing 20 of 200. Type to narrow the list.')).toBeTruthy();

    fireEvent.change(input, { target: { value: 'k-137' } });
    fireEvent.click(screen.getByRole('option', { name: /Customer 137/ }));
    expect(chosen).toHaveBeenLastCalledWith('c137');
    expect(input.value).toBe('Customer 137');

    fireEvent.change(input, { target: { value: 'nobody' } });
    expect(screen.getByText('Nothing matches.')).toBeTruthy();
    fireEvent.blur(input);
    expect(input.value).toBe('Customer 137');
  });

  it('works from the keyboard and can be emptied', () => {
    const chosen = vi.fn();
    render(<Field n={200} onChange={chosen} />);
    const input = screen.getByRole('combobox', { name: 'Customer' }) as HTMLInputElement;
    fireEvent.keyDown(input, { key: 'ArrowDown' });
    fireEvent.keyDown(input, { key: 'ArrowDown' });
    fireEvent.keyDown(input, { key: 'Enter' });
    expect(chosen).toHaveBeenLastCalledWith('c0');
    fireEvent.keyDown(input, { key: 'ArrowDown' });
    fireEvent.keyDown(input, { key: 'Escape' });
    expect(screen.queryByRole('listbox')).toBeNull();
    fireEvent.keyDown(input, { key: 'ArrowDown' });
    fireEvent.keyDown(input, { key: 'Enter' });
    expect(chosen).toHaveBeenLastCalledWith('');
  });
});

function Rows({ filter }: { filter: string }) {
  const { shown, more } = useShown(
    customers(45).filter((c) => c.label.includes(filter)),
    filter,
  );
  return (
    <>
      <ul>
        {shown.map((c) => (
          <li key={c.value}>{c.label}</li>
        ))}
      </ul>
      {more}
    </>
  );
}

describe('useShown', () => {
  it('shows twenty rows, then the next ones, and starts again with another filter', () => {
    const screenOf = (filter: string) => (
      <I18nProvider initialLocale="en">
        <Rows filter={filter} />
      </I18nProvider>
    );
    const { rerender } = render(screenOf(''));
    expect(screen.getAllByRole('listitem')).toHaveLength(20);
    fireEvent.click(screen.getByRole('button', { name: 'Show more' }));
    expect(screen.getAllByRole('listitem')).toHaveLength(40);
    rerender(screenOf('Customer'));
    expect(screen.getAllByRole('listitem')).toHaveLength(20);
    rerender(screenOf('Customer 4'));
    expect(screen.queryByRole('button', { name: 'Show more' })).toBeNull();
  });
});

describe('everyPage', () => {
  it('follows the cursor to the last page', async () => {
    const load = vi.fn((cursor: string | null) =>
      Promise.resolve({ items: [cursor ?? 'first'], page: { total: 3, nextCursor: cursor === 'b' ? null : cursor ? 'b' : 'a' } }),
    );
    expect(await everyPage(load)).toEqual(['first', 'a', 'b']);
  });
});
