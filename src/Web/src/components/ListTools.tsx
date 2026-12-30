// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The tools above a list (PSCP-139, docs/63 §14): one search field, a few selects, an order. The same on every list, so what
// a person learns on one works on all. Filters live in the address (router.tsx, useFilters).
import { Children, isValidElement, useEffect, useId, useRef, useState, type ComponentProps, type ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';

/** A phone shows the search and one button for the rest, with how many filters are set, so the list starts on the first screen. */
export function ListTools({ children }: { children: ReactNode }) {
  const { t } = useI18n();
  const id = useId();
  const [open, setOpen] = useState(false);
  const all = Children.toArray(children);
  const search = all.filter((c) => isValidElement(c) && c.type === SearchField);
  const rest = all.filter((c) => !search.includes(c));
  const set = rest.filter(
    (c) =>
      isValidElement(c) &&
      ((c.type === FilterSelect && (c.props as ComponentProps<typeof FilterSelect>).value) ||
        (c.type === FilterToggle && (c.props as ComponentProps<typeof FilterToggle>).pressed)),
  ).length;
  return (
    <div className="list-tools" role="search">
      {search}
      {rest.length > 0 && (
        <>
          <button type="button" className="list-tools__toggle list-tools__more" aria-expanded={open} aria-controls={id} onClick={() => setOpen(!open)}>
            {t('list.filters')}
            {set > 0 && <span className="list-tools__count">{set}</span>}
          </button>
          <div id={id} className={open ? 'list-tools__rest is-open' : 'list-tools__rest'}>
            {rest}
          </div>
        </>
      )}
    </div>
  );
}

/** Asks only after the person stops typing. An address changed elsewhere, such as by "clear filters", is taken over. */
export function SearchField({ label, value, onChange, delayMs = 250 }: { label: string; value: string; onChange: (value: string) => void; delayMs?: number }) {
  const { t } = useI18n();
  const [text, setText] = useState(value);
  const [known, setKnown] = useState(value);
  if (known !== value) {
    setKnown(value);
    if (text.trim() !== value) setText(value);
  }
  const say = useRef(onChange);
  useEffect(() => {
    say.current = onChange;
  });
  useEffect(() => {
    if (text.trim() === value) return;
    const timer = setTimeout(() => say.current(text.trim()), delayMs);
    return () => clearTimeout(timer);
  }, [text, value, delayMs]);
  return (
    <label className="field list-tools__search">
      <span className="visually-hidden">{label}</span>
      <input
        type="search"
        value={text}
        onChange={(e) => setText(e.target.value)}
        placeholder={label}
        maxLength={100}
        spellCheck={false}
        autoComplete="off"
        aria-label={`${t('list.search')}: ${label}`}
      />
    </label>
  );
}

/** The search of a list the screen holds in full. A handful of rows needs none, so it comes only with a longer list. */
export function ShortListSearch({ label, value, rows, onChange }: { label: string; value: string; rows: number; onChange: (value: string) => void }) {
  if (rows < 6 && !value) return null;
  return (
    <ListTools>
      <SearchField label={label} value={value} onChange={onChange} />
    </ListTools>
  );
}

export interface Choice {
  value: string;
  label: string;
}

/** A filter with one value; the empty one shows everything and says of what. */
export function FilterSelect({
  label,
  all,
  value,
  options,
  onChange,
}: {
  label: string;
  all: string;
  value: string;
  options: Choice[];
  onChange: (value: string) => void;
}) {
  return (
    <label className={`field list-tools__filter${value ? ' is-set' : ''}`}>
      <span className="visually-hidden">{label}</span>
      <select value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">{all}</option>
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </select>
    </label>
  );
}

/** A filter that is on or off, with how many rows it leaves. */
export function FilterToggle({ label, count, pressed, onChange }: { label: string; count?: number; pressed: boolean; onChange: (pressed: boolean) => void }) {
  return (
    <button type="button" className="list-tools__toggle" aria-pressed={pressed} onClick={() => onChange(!pressed)}>
      {label}
      {count !== undefined && <span className="list-tools__count">{count}</span>}
    </button>
  );
}

/** The order as a list to choose from: on a phone the headings of a table are not there to click. */
export function SortSelect({
  value,
  desc,
  options,
  onChange,
}: {
  value: string;
  desc: boolean;
  options: Choice[];
  onChange: (value: string, desc: boolean) => void;
}) {
  const { t } = useI18n();
  return (
    <span className="list-tools__sort">
      <label className="field">
        <span className="visually-hidden">{t('list.sort')}</span>
        <select value={value} onChange={(e) => onChange(e.target.value, false)}>
          {options.map((o) => (
            <option key={o.value} value={o.value}>
              {t('list.sortBy').replace('{order}', o.label)}
            </option>
          ))}
        </select>
      </label>
      <button
        type="button"
        className="list-tools__direction"
        aria-pressed={desc}
        aria-label={t('list.reverse')}
        title={t('list.reverse')}
        onClick={() => onChange(value, !desc)}
      >
        <span aria-hidden="true">{desc ? '↑' : '↓'}</span>
      </button>
    </span>
  );
}

/** A heading that sorts by its column; a second click turns the order round. */
export function SortTh({
  by,
  sort,
  desc,
  onSort,
  children,
}: {
  by: string;
  sort: string;
  desc: boolean;
  onSort: (sort: string, desc: boolean) => void;
  children: ReactNode;
}) {
  const current = sort === by;
  return (
    <th scope="col" aria-sort={current ? (desc ? 'descending' : 'ascending') : 'none'}>
      <button type="button" className="sort-th" onClick={() => onSort(by, current && !desc)}>
        {children}
        <span className="sort-th__mark" aria-hidden="true">
          {current ? (desc ? '↑' : '↓') : ''}
        </span>
      </button>
    </th>
  );
}

/** How many rows a filter left, and the way back to all of them. */
export function FilterNote({ shown, all, active, onClear }: { shown: number; all: number; active: boolean; onClear: () => void }) {
  const { t } = useI18n();
  if (!active) return null;
  return (
    <p className="hint list-tools__note" role="status">
      {t('list.shown').replace('{shown}', String(shown)).replace('{all}', String(all))}{' '}
      <button type="button" className="text-button" onClick={onClear}>
        {t('list.clear')}
      </button>
    </p>
  );
}
