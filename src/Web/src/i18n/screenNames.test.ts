// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { menu, settings, settingsEntry } from '../navigation';
import { messages } from './messages';

const root = join(process.cwd(), '..', '..');
const read = (path: string) => readFileSync(join(root, path), 'utf8');

/**
 * Text outside the application that names its screens. A new name here would otherwise only show up when a customer
 * looks for a button that is gone, or when T-HOST-02 stops a release (PSCP-126).
 */
describe('names of screens outside the application', () => {
  it.each([
    ['en', 'INSTALL.md'],
    ['en', 'RUNBOOK.md'],
    ['pl', 'INSTALL.pl.md'],
    ['pl', 'RUNBOOK.pl.md'],
  ] as const)('the operator guide (%s, %s) leads to screens that exist', (locale, file) => {
    const t = messages[locale];
    const paths = new Set([
      ...settings.flatMap((g) => g.entries.map((e) => `${t[settingsEntry.key]} → ${t[e.key]}`)),
      ...menu.flatMap((e) => (e.tabs ?? []).map((s) => `${t[e.key]} → ${t[s.key]}`)),
    ]);
    const named = [...read(`deploy/guide/${file}`).matchAll(/\*\*([^*]+ → [^*]+?):?\*\*/g)].map((m) => m[1] as string);
    expect(named.length).toBeGreaterThan(2);
    expect(named.filter((n) => !paths.has(n))).toEqual([]);
  });

  it('the first day of a customer (T-HOST-02) presses buttons and tabs that exist', () => {
    const words = new Set<string>(Object.values(messages.en));
    const walk = read('scripts/first-day/walk.cjs');
    const pressed = [
      ...walk.matchAll(/\b(?:button|tab)\('([^']+)'\)/g),
      ...walk.matchAll(/\bopen\([^,]+, '([^']+)'\)/g),
      ...walk.matchAll(/locator\('summary'(?:, \{ hasText: |\)\.getByText\()'([^']+)'/g),
      ...walk.matchAll(/getByRole\('(?:button|link|heading)', \{ (?:level: 1, )?name: '([^']+)'/g),
    ].map((m) => (m[1] as string).replace(/\(\d+\)/, '({count})'));
    // Names of data, not of screens.
    const data = ['lab-app-b102', 'Lab App', 'Demo customer C'];
    expect(pressed.length).toBeGreaterThan(30);
    expect([...new Set(pressed)].filter((p) => !words.has(p) && !data.includes(p))).toEqual([]);
    // What the walk waits to read after a click; texts with numbers are put together by the screens.
    const awaited = [...walk.matchAll(/getByText\(\/\^?([^/\d]+)\/\)/g)].map((m) => m[1] as string);
    expect(awaited.length).toBeGreaterThan(2);
    expect(awaited.filter((text) => ![...words].some((w) => w.includes(text)))).toEqual([]);
    // A tab can be renamed while its old name lives on as a heading elsewhere.
    const tabs = new Set(Object.entries(messages.en).flatMap(([key, text]) => (key.includes('.tab.') ? [text as string] : [])));
    const opened = [...walk.matchAll(/\btab\('([^']+)'\)/g)].map((m) => m[1] as string);
    expect(opened.length).toBeGreaterThan(5);
    expect(opened.filter((name) => !tabs.has(name))).toEqual([]);
  });
});
