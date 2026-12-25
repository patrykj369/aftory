// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { ThemeButton, ThemeChoice } from './components/ThemeSwitch';
import { I18nProvider } from './i18n/I18nProvider';
import { startTheme, startThemeInPage } from './theme';

const shown = () => document.documentElement.dataset.theme;
const kept = () => window.localStorage.getItem('aftory.theme');

afterEach(() => {
  cleanup();
  window.localStorage.clear();
  act(startTheme);
});

const renderSwitch = () =>
  render(
    <I18nProvider initialLocale="en">
      <ThemeButton />
      <ThemeChoice />
    </I18nProvider>,
  );

describe('theme', () => {
  it('follows the system until somebody chooses, then keeps the choice', () => {
    startTheme();
    renderSwitch();
    expect(shown()).toBeUndefined();
    fireEvent.click(screen.getByRole('button', { name: 'Light' }));
    expect([shown(), kept()]).toEqual(['light', 'light']);
    fireEvent.click(screen.getByRole('button', { name: 'Switch to the dark theme' }));
    expect([shown(), kept()]).toEqual(['dark', 'dark']);
    expect(screen.getByRole('button', { name: 'Dark' }).getAttribute('aria-pressed')).toBe('true');
    fireEvent.click(screen.getByRole('button', { name: 'System' }));
    expect([shown(), kept()]).toEqual([undefined, null]);
  });

  it('starts from the kept choice and ignores a value it does not know', () => {
    window.localStorage.setItem('aftory.theme', 'light');
    startTheme();
    expect(shown()).toBe('light');
    window.localStorage.setItem('aftory.theme', 'pink');
    startTheme();
    expect(shown()).toBeUndefined();
  });

  it('stores nothing in the browser demo', () => {
    startThemeInPage('light');
    renderSwitch();
    expect(shown()).toBe('light');
    fireEvent.click(screen.getByRole('button', { name: 'Dark' }));
    expect([shown(), kept()]).toEqual(['dark', null]);
  });
});
