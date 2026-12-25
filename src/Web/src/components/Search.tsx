// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useId, useRef, useState, type KeyboardEvent as ReactKeyboardEvent } from 'react';
import type { Membership } from '../api/identity';
import { minSearchLength, searchRecords, type FoundRecord, type RecordKind, type SearchResult } from '../api/search';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { menu, sees, settings, settingsEntry } from '../navigation';
import { Link, navigate } from '../router';

/** The questions of the day, one click away before anything is typed. They open a list with its filter on. */
export const shortcuts: { key: MessageKey; href: string }[] = [
  { key: 'search.quick.alerts', href: '/security-alerts?priority=immediate' },
  { key: 'search.quick.exploited', href: '/vulnerabilities?exploited=true' },
  { key: 'search.quick.toAssess', href: '/vulnerabilities?filter=to_assess' },
  { key: 'search.quick.affected', href: '/vulnerabilities?filter=affected' },
  { key: 'search.quick.overdue', href: '/installations?update=overdue' },
  { key: 'search.quick.eol', href: '/installations?support=eol' },
  { key: 'search.quick.unknown', href: '/installations?update=unknown' },
  { key: 'search.quick.campaigns', href: '/campaigns?status=open&sort=due' },
];

const address: Record<RecordKind, (r: FoundRecord) => string> = {
  vulnerability: (r) => `/vulnerabilities?vulnerabilityId=${encodeURIComponent(r.id)}`,
  installation: (r) => `/installations/${r.id}`,
  customer: (r) => `/customers/${r.id}`,
  product: (r) => `/products/${r.id}`,
  release: (r) => `/releases/${r.id}`,
  campaign: (r) => `/campaigns/${r.id}`,
};

/** Where all matches of a kind are listed, when that list can be searched for the same text. */
const list: Partial<Record<RecordKind, string>> = {
  vulnerability: '/vulnerabilities',
  installation: '/installations',
  customer: '/customers',
  product: '/products',
  campaign: '/campaigns',
};

interface Row {
  href: string;
  title: string;
  context: string[];
  /** Identifiers read better in the fixed-width type. */
  mono?: boolean;
  more?: boolean;
}

interface Group {
  key: string;
  label: string;
  rows: Row[];
}

/** Without case and without the marks of Polish letters, so "zgloszenia" finds "Zgłoszenia". */
const plain = (text: string) =>
  text
    .toLowerCase()
    .replaceAll('ł', 'l')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '');

/** Opens with the button in the top bar, Ctrl+K (⌘K) or "/" from any screen (PSCP-139, docs/63 §14). */
export function Search({ tenant, find = searchRecords, delayMs = 180 }: { tenant: Membership; find?: typeof searchRecords; delayMs?: number }) {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const typing = e.target instanceof HTMLElement && (e.target.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(e.target.tagName));
      const asked =
        ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 'k') || (e.key === '/' && !typing && !e.ctrlKey && !e.metaKey && !e.altKey);
      if (!asked) return;
      e.preventDefault();
      setOpen(true);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  return (
    <>
      <button ref={button} type="button" className="search-open" aria-haspopup="dialog" aria-keyshortcuts="Control+K Meta+K /" onClick={() => setOpen(true)}>
        <svg viewBox="0 0 16 16" width="15" height="15" aria-hidden="true">
          <circle cx="7" cy="7" r="4.6" fill="none" stroke="currentColor" strokeWidth="1.6" />
          <path d="m10.5 10.5 3.6 3.6" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" />
        </svg>
        <span className="search-open__text">{t('search.open')}</span>
        <kbd aria-hidden="true">Ctrl K</kbd>
      </button>
      {open && (
        <SearchDialog
          tenant={tenant}
          find={find}
          delayMs={delayMs}
          onClose={(back) => {
            setOpen(false);
            if (back) button.current?.focus();
          }}
        />
      )}
    </>
  );
}

function SearchDialog({
  tenant,
  find,
  delayMs,
  onClose,
}: {
  tenant: Membership;
  find: typeof searchRecords;
  delayMs: number;
  onClose: (back: boolean) => void;
}) {
  const { t } = useI18n();
  const id = useId();
  const [text, setText] = useState('');
  const [answer, setAnswer] = useState<{ q: string; result: SearchResult | 'failed' } | null>(null);
  const [chosen, setChosen] = useState(0);
  const input = useRef<HTMLInputElement>(null);
  const results = useRef<HTMLDivElement>(null);
  const q = text.trim();
  const long = q.length >= minSearchLength;

  useEffect(() => {
    input.current?.focus();
    // The page behind does not move while the search lies over it.
    const { overflow } = document.body.style;
    document.body.style.overflow = 'hidden';
    return () => {
      document.body.style.overflow = overflow;
    };
  }, []);

  useEffect(() => {
    if (!long) return;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      find(tenant.tenantId, q, controller.signal).then(
        (result) => {
          setAnswer({ q, result });
          setChosen(0);
        },
        () => !controller.signal.aborted && setAnswer({ q, result: 'failed' }),
      );
    }, delayMs);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [find, tenant.tenantId, q, long, delayMs]);

  const screens = [...menu.flatMap((e) => [e, ...(e.tabs ?? [])]), settingsEntry, ...settings.flatMap((g) => g.entries)].filter((e) => sees(tenant, e));
  const groups: Group[] = [];
  if (!q) groups.push({ key: 'shortcuts', label: t('search.shortcuts'), rows: shortcuts.map((s) => ({ href: s.href, title: t(s.key), context: [] })) });
  else {
    // The last answer stays until the next one is here, so the list does not blink with every letter.
    if (long && answer && answer.result !== 'failed')
      for (const g of answer.result.groups)
        groups.push({
          key: g.kind,
          label: t(`search.kind.${g.kind}` as MessageKey),
          rows: [
            ...g.items.map((r) => ({
              href: address[g.kind](r),
              title: r.title,
              context: r.context,
              mono: g.kind === 'vulnerability' || g.kind === 'installation' || g.kind === 'release',
            })),
            ...(g.total > g.items.length && list[g.kind]
              ? [
                  {
                    href: `${list[g.kind]}?q=${encodeURIComponent(answer.q)}`,
                    title: t('search.more').replace('{count}', String(g.total - g.items.length)),
                    context: [],
                    more: true,
                  },
                ]
              : []),
          ],
        });
    const seen = new Set<string>();
    const rows = screens
      .filter((e) => plain(t(e.key)).includes(plain(q)) && !seen.has(e.href) && seen.add(e.href))
      .slice(0, 5)
      .map((e) => ({ href: e.href, title: t(e.key), context: [] }));
    if (rows.length > 0) groups.push({ key: 'screens', label: t('search.screens'), rows });
  }

  const rows = groups.flatMap((g) => g.rows);
  const at = Math.min(chosen, rows.length - 1);
  const go = (row: Row | undefined) => {
    if (!row) return;
    onClose(false);
    navigate(row.href);
  };
  const move = (to: number) => {
    setChosen(to);
    results.current?.querySelectorAll('[role="option"]')[to]?.scrollIntoView?.({ block: 'nearest' });
  };
  const onKey = (e: ReactKeyboardEvent) => {
    if (e.key === 'Escape') onClose(true);
    else if (e.key === 'ArrowDown' && rows.length > 0) move((at + 1) % rows.length);
    else if (e.key === 'ArrowUp' && rows.length > 0) move((at - 1 + rows.length) % rows.length);
    // While an answer is on its way, Enter would open a row of the one before.
    else if (e.key === 'Enter' && (!long || answer?.q === q)) go(rows[at]);
    // The dialog holds one field; everything else in it is reached with the arrows.
    else if (e.key !== 'Tab') return;
    e.preventDefault();
    e.stopPropagation();
  };

  let index = -1;
  return (
    <div className="search" onPointerDown={(e) => e.target === e.currentTarget && onClose(true)}>
      <div className="search__box" role="dialog" aria-modal="true" aria-label={t('search.title')} onKeyDown={onKey}>
        <div className="search__head">
          <input
            ref={input}
            type="search"
            role="combobox"
            aria-label={t('search.title')}
            aria-expanded="true"
            aria-controls={`${id}-list`}
            aria-activedescendant={rows.length > 0 ? `${id}-${at}` : undefined}
            value={text}
            onChange={(e) => {
              setText(e.target.value);
              setChosen(0);
            }}
            placeholder={t('search.placeholder')}
            maxLength={100}
            spellCheck={false}
            autoComplete="off"
          />
          <button type="button" className="search__close" tabIndex={-1} aria-label={t('search.close')} onClick={() => onClose(true)}>
            Esc
          </button>
        </div>
        <div ref={results} id={`${id}-list`} className="search__results" role="listbox" aria-label={t('search.title')}>
          {groups.map((g) => (
            <div key={g.key} role="group" aria-labelledby={`${id}-${g.key}`}>
              <h2 id={`${id}-${g.key}`} className="search__kind">
                {g.label}
              </h2>
              {g.rows.map((r) => {
                index += 1;
                const n = index;
                return (
                  <Link
                    key={r.href}
                    id={`${id}-${n}`}
                    role="option"
                    aria-selected={n === at}
                    tabIndex={-1}
                    className={`search__row${r.more ? ' search__row--more' : ''}`}
                    href={r.href}
                    onClick={() => onClose(false)}
                    onPointerMove={() => n !== at && setChosen(n)}
                  >
                    <span className={r.mono ? 'mono' : undefined}>{r.title}</span>
                    {r.context.length > 0 && <span className="search__context">{r.context.join(' · ')}</span>}
                  </Link>
                );
              })}
            </div>
          ))}
        </div>
        <p className="search__say" role="status">
          {long && answer?.result === 'failed' && t('search.failed')}
          {long && answer?.q === q && answer.result !== 'failed' && rows.length === 0 && t('search.none').replace('{query}', q)}
        </p>
        <p className="search__keys" aria-hidden="true">
          {t('search.keys')}
        </p>
      </div>
    </div>
  );
}
