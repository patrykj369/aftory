// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// One record out of many (PSCP-173, docs/63 §18). A short list is the browser's own select; a long one is searched by typing,
// because nobody finds a customer by scrolling through two hundred names.
import { useId, useRef, useState, type KeyboardEvent } from 'react';
import { useI18n } from '../i18n/I18nProvider';
import { holds } from './listOrder';

export interface PickOption {
  value: string;
  label: string;
  /** A second name to find it by, such as the identifier. */
  hint?: string;
}

/** Up to this many options a plain select is quicker. */
export const plainSelect = 50;
const shownAtOnce = 20;

/** A field near the bottom of the window opens its list below the edge; the page moves just enough to show it. */
const bringIntoView = (popup: HTMLElement | null) => popup?.scrollIntoView?.({ block: 'nearest' });

export interface PickProps {
  options: PickOption[];
  value: string;
  /** The first option, with no value: everything, or what to choose. */
  all: string;
  required?: boolean;
  onChange: (value: string) => void;
}

/** Only the control; the label around it belongs to the caller. */
export function Pick(props: PickProps) {
  const { options, value, all, required, onChange } = props;
  if (options.length > plainSelect) return <SearchedPick {...props} />;
  return (
    <select value={value} required={required} onChange={(e) => onChange(e.target.value)}>
      <option value="">{all}</option>
      {options.map((o) => (
        <option key={o.value} value={o.value}>
          {o.label}
        </option>
      ))}
    </select>
  );
}

function SearchedPick({ options, value, all, required, onChange }: PickProps) {
  const { t } = useI18n();
  const id = useId();
  const input = useRef<HTMLInputElement>(null);
  const [text, setText] = useState<string | null>(null);
  const [active, setActive] = useState(0);
  const open = text !== null;
  const wanted = (text ?? '').trim();
  const found = wanted ? options.filter((o) => holds(wanted, o.label, o.hint)) : options;
  const shown: PickOption[] = [...(wanted ? [] : [{ value: '', label: all }]), ...found.slice(0, shownAtOnce)];
  const current = options.find((o) => o.value === value)?.label ?? '';

  const show = () => {
    if (open) return;
    setText('');
    setActive(0);
  };
  const choose = (option: PickOption | undefined) => {
    if (!option) return;
    onChange(option.value);
    setText(null);
  };
  const key = (e: KeyboardEvent) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!open) return show();
      const next = Math.min(Math.max(active + (e.key === 'ArrowDown' ? 1 : -1), 0), Math.max(shown.length - 1, 0));
      setActive(next);
      document.getElementById(`${id}-${next}`)?.scrollIntoView?.({ block: 'nearest' });
    } else if (e.key === 'Enter' && open) {
      e.preventDefault();
      choose(shown[active]);
    } else if (e.key === 'Escape' && open) {
      e.preventDefault();
      e.stopPropagation();
      setText(null);
    }
  };

  return (
    <span className="pick">
      <input
        ref={input}
        type="text"
        role="combobox"
        aria-expanded={open}
        aria-controls={open ? `${id}-list` : undefined}
        aria-autocomplete="list"
        aria-activedescendant={open && shown.length > 0 ? `${id}-${active}` : undefined}
        aria-describedby={open ? `${id}-note` : undefined}
        value={text ?? current}
        placeholder={open && current ? current : all}
        required={required}
        spellCheck={false}
        autoComplete="off"
        onClick={show}
        onKeyDown={key}
        onChange={(e) => {
          setText(e.target.value);
          setActive(0);
        }}
        onBlur={() => setText(null)}
      />
      {open && (
        // The press must not take the focus away before the click arrives.
        <span ref={bringIntoView} className="pick__popup" onMouseDown={(e) => e.preventDefault()}>
          <span role="listbox" id={`${id}-list`} aria-label={all} className="pick__list">
            {shown.map((o, i) => (
              <span
                key={o.value}
                id={`${id}-${i}`}
                role="option"
                aria-selected={o.value === value}
                className={`pick__option${i === active ? ' is-active' : ''}`}
                onMouseMove={() => i !== active && setActive(i)}
                onClick={(e) => {
                  e.preventDefault();
                  choose(o);
                }}
              >
                <span>{o.label}</span>
                {o.hint && o.hint !== o.label && <span className="hint">{o.hint}</span>}
              </span>
            ))}
          </span>
          <span id={`${id}-note`} role="status" className="pick__note">
            {found.length === 0
              ? t('list.none')
              : found.length > shownAtOnce
                ? t('pick.more').replace('{shown}', String(shownAtOnce)).replace('{all}', String(found.length))
                : t('list.shown').replace('{shown}', String(found.length)).replace('{all}', String(options.length))}
          </span>
        </span>
      )}
    </span>
  );
}
