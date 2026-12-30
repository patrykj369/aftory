// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { auditActions, auditObjects } from './auditWords';

const files = (dir: string): string[] =>
  readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
    e.isDirectory() ? (['bin', 'obj', 'Migrations'].includes(e.name) ? [] : files(join(dir, e.name))) : e.name.endsWith('.cs') ? [join(dir, e.name)] : [],
  );
const source = ['Api', 'Infrastructure', 'Worker'].flatMap((p) => files(join(process.cwd(), '..', p))).map((f) => readFileSync(f, 'utf8'));

/** The arguments of every audit call, cut at the end of the statement. */
const calls = source.flatMap((text) => [...text.matchAll(/(?:(?:audit|AuditLog>\(\))\s*\.(?:Add|AppendAsync)\(|denied\.RecordAsync\(audit, )([^;]*);/g)].map((m) => m[1] ?? ''));

/** Codes put together from parts: units of the installed base, states of a source, Jira links, ends of an AI task, e-mailed links. */
const composed = [
  ...['installation', 'node'].flatMap((u) => ['decommissioned', 'withdrawal_requested', 'reinstated'].map((k) => `${u}.${k}`)),
  ...['source.activated', 'source.suspended', 'source.revoked', 'jira.issue_created', 'jira.issue_linked'],
  ...['ai_task.completed', 'ai_task.failed', 'ai_task.unavailable'],
  ...['invitation.mailed', 'account.password_link_mailed'],
];

describe('audit words', () => {
  const literal = /^[^,]*/;
  const written = new Set([
    ...calls.flatMap((c) => [...(literal.exec(c)?.[0] ?? '').matchAll(/"([a-z_]+\.[a-z_]+)"/g)].map((m) => m[1] as string)),
    ...composed,
  ]);

  it('has words for every action the server writes, and none for actions it does not', () => {
    expect(calls.length).toBeGreaterThan(150);
    expect([...written].filter((a) => !auditActions[a])).toEqual([]);
    expect(Object.keys(auditActions).filter((a) => !written.has(a))).toEqual([]);
  });

  it('has words for every kind of object', () => {
    const kinds = new Set(
      calls.flatMap((c) =>
        [...c.matchAll(/objectType: (?:[^",]*\? null : )?"([a-z_]+)"|AuditOutcome\.\w+,\s*"([a-z_]+)"/g)].map((m) => (m[1] ?? m[2]) as string),
      ),
    );
    expect(kinds.size).toBeGreaterThan(40);
    expect([...kinds].filter((k) => !auditObjects[k])).toEqual([]);
  });

  it('is written in both languages without leftovers', () => {
    for (const words of [...Object.values(auditActions), ...Object.values(auditObjects)]) {
      expect(words.en.trim()).not.toBe('');
      expect(words.pl.trim()).not.toBe('');
    }
    const pl = Object.values(auditActions).map((x) => x.pl);
    expect(pl.filter((x, i) => pl.indexOf(x) !== i)).toEqual([]);
  });
});
