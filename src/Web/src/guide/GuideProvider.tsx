// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Leads a person through the real screens (PSCP-128, docs/97). It opens screens, frames the section a step is about and
// follows what the person clicks. It never fills in a field and never presses a button that changes data.
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { Role } from '../api/identity';
import { currentSearch, navigate, useSearchParam } from '../router';
import { guidesFor, isAt, isOnScreen, needsRecord, screenOf, tabbed, type Guide, type Step } from './guides';

/** Where the guide keeps what the person has been through: "kept" for good, "tab" until the tab is closed. */
export interface GuideMemory {
  read: (kind: 'kept' | 'tab', key: string) => string | null;
  write: (kind: 'kept' | 'tab', key: string, value: string) => void;
}

const storage = (kind: 'kept' | 'tab') => (kind === 'kept' ? window.localStorage : window.sessionStorage);

const browserMemory: GuideMemory = {
  read: (kind, key) => {
    try {
      return storage(kind).getItem(key);
    } catch {
      return null;
    }
  },
  write: (kind, key, value) => {
    try {
      storage(kind).setItem(key, value);
    } catch {
      // Storage can be blocked; the guide then starts afresh after a reload.
    }
  },
};

/** The browser demo (PSCP-127) gives its own memory, because it stores nothing in the browser. */
export const GuideMemoryContext = createContext<GuideMemory>(browserMemory);

interface Run {
  id: string;
  index: number;
  /** Address each step was last seen at, so "back" returns to the same record. */
  places: Record<number, string>;
  ended: boolean;
}

interface Kept {
  done: string[];
  /** The person answered the invitation on the overview, or started a guide without it. */
  welcomed: boolean;
}

interface GuideValue {
  guides: Guide[];
  path: string;
  open: boolean;
  run: Run | null;
  guide: Guide | null;
  step: Step | null;
  /** The step is on another screen than the one in view. */
  elsewhere: boolean;
  /** The section of the step is not on the screen. */
  absent: boolean;
  /** The next step needs a record and the list has none. */
  empty: boolean;
  kept: Kept;
  start: (id: string) => void;
  next: () => void;
  back: () => void;
  skip: () => void;
  comeBack: () => void;
  toggle: () => void;
  close: () => void;
  leave: () => void;
  dismissWelcome: () => void;
}

const GuideContext = createContext<GuideValue | null>(null);

/** Null outside the application frame, such as in a test of one screen. */
export const useGuide = () => useContext(GuideContext);

const parsed = <T,>(text: string | null, check: (value: Partial<T>) => boolean): T | null => {
  if (!text) return null;
  try {
    const value = JSON.parse(text) as Partial<T> | null;
    return value && check(value) ? (value as T) : null;
  } catch {
    return null;
  }
};

/** The section a step is about: the first of its marks that can be seen. */
export function markedElement(mark: string | undefined): Element | null {
  for (const one of mark?.split(', ') ?? []) {
    const found = one.startsWith('.') ? document.querySelector(one) : document.getElementById(one);
    const element = found?.closest('section') ?? found;
    if (element && (element.checkVisibility?.() ?? true)) return element;
  }
  return null;
}

/** Address of the first record that the step in view offers and the next one needs. */
function firstRecord(from: Step, to: Step): string | null {
  for (const root of [markedElement(from.mark), document.getElementById('main')]) {
    for (const link of root?.querySelectorAll('a[href]') ?? []) {
      const href = (link.getAttribute('href') ?? '').replace(/^#(?=\/)/, '');
      if (isOnScreen(to.at, href)) return tabbed(href, to.at);
    }
  }
  return null;
}

/** The person moved to another screen: the guide follows when it is the screen of the next step, whichever tab it opened on. */
function follow(run: Run | null, guide: Guide | undefined, path: string): Run | null {
  if (!run || run.ended || !guide) return run;
  const current = guide.steps[run.index];
  const next = guide.steps[run.index + 1];
  if (!current || isAt(current.at, path) || !next || !isOnScreen(next.at, path)) return run;
  // Another tab of the same record is not a step forward unless it is the very tab of the next step.
  if (isOnScreen(current.at, path) && !isAt(next.at, path)) return run;
  const places = Object.fromEntries(Object.entries(run.places).filter(([i]) => Number(i) <= run.index));
  return { ...run, index: run.index + 1, places: { ...places, [run.index + 1]: tabbed(path, next.at) } };
}

const settleMs = 1500;
const absentMs = 2500;

/** Frames the section of the step, brings it into view and opens its folded form. */
function useMark(step: Step | null, key: string): boolean {
  const [absentAt, setAbsentAt] = useState<string | null>(null);
  useEffect(() => {
    if (!step?.mark) return;
    let marked: Element | null = null;
    let unfolded = false;
    // Data arrive in pieces and push the section down, so it is brought into view again until the page settles or the person scrolls.
    let holds = true;
    const release = () => {
      holds = false;
    };
    const calm = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    const show = () => {
      const element = markedElement(step.mark);
      if (element !== marked) {
        marked?.removeAttribute('data-guide-mark');
        element?.setAttribute('data-guide-mark', '');
        marked = element;
        if (element) setAbsentAt(null);
      }
      if (!element) return;
      const form = step.unfold && !unfolded ? (element.querySelector<HTMLDetailsElement>('details.add-form') ?? element.querySelector('details')) : null;
      if (form) {
        form.open = true;
        unfolded = true;
      }
      if (!holds) return;
      // The menu and the bar stay in place while the page scrolls; at its top both are whole on every screen size.
      if (element.closest('.sidebar, .topbar')) {
        window.scrollTo(0, 0);
        return;
      }
      const panel = document.querySelector('.guide');
      const covers = panel && getComputedStyle(panel).position === 'fixed';
      const bottom = covers ? panel.getBoundingClientRect().top : window.innerHeight;
      const box = element.getBoundingClientRect();
      if (box.top < 60 || box.bottom > bottom) element.scrollIntoView?.({ block: 'start', behavior: calm ? 'auto' : 'smooth' });
    };
    show();
    const observer = new MutationObserver(show);
    observer.observe(document.body, { childList: true, subtree: true });
    const settled = window.setTimeout(release, settleMs);
    const missing = window.setTimeout(() => !marked && setAbsentAt(key), absentMs);
    const events = ['wheel', 'touchmove', 'keydown', 'pointerdown'] as const;
    for (const e of events) window.addEventListener(e, release, { passive: true });
    return () => {
      observer.disconnect();
      window.clearTimeout(settled);
      window.clearTimeout(missing);
      for (const e of events) window.removeEventListener(e, release);
      marked?.removeAttribute('data-guide-mark');
    };
  }, [step, key]);
  return absentAt === key;
}

export function GuideProvider({
  path: screen,
  roles,
  limited = false,
  userId,
  children,
}: {
  path: string;
  roles: readonly Role[];
  /** Sees chosen products only (PSCP-149). */
  limited?: boolean;
  userId: string;
  children: ReactNode;
}) {
  // A tab of a record is a place of its own for the guide (docs/63 §11).
  const tab = useSearchParam('tab');
  const path = tab ? `${screen}?tab=${tab}` : screen;
  const memory = useContext(GuideMemoryContext);
  const guides = useMemo(() => guidesFor(roles, limited), [roles, limited]);
  const keptKey = `aftory.guide.${userId}`;
  const runKey = `aftory.guide.run.${userId}`;
  const [kept, setKept] = useState<Kept>(() => parsed<Kept>(memory.read('kept', keptKey), (v) => Array.isArray(v.done)) ?? { done: [], welcomed: false });
  const [state, setState] = useState<{ seen: string; run: Run | null; open: boolean; empty: boolean; moved: boolean }>(() => {
    const run = parsed<Run>(memory.read('tab', runKey), (v) => typeof v.index === 'number' && typeof v.places === 'object');
    return { seen: path, run, open: run !== null && path !== '/guide', empty: false, moved: false };
  });

  // A run saved for other roles, or by an earlier version, may point at something that is not there.
  const guide = guides.find((g) => g.id === state.run?.id);
  const run = guide?.steps[state.run?.index ?? -1] ? state.run : null;
  if (state.seen !== path) {
    // The page of all instructions needs no panel beside it: it starts one, or continues the one in hand.
    const listed = path === '/guide';
    const after = follow(run, guide, path);
    setState({ seen: path, run: listed && run?.ended ? null : after, open: state.open && !listed, empty: false, moved: after !== run });
  }

  const step = (run && !run.ended && guide?.steps[run.index]) || null;
  const elsewhere = step !== null && !isAt(step.at, path);
  // Clicking a record opens its first tab; when the guide followed the click, it goes on to the tab of its step.
  const place = run && step ? run.places[run.index] : undefined;
  const followed = elsewhere && place !== undefined && state.moved && isOnScreen(step.at, path) ? place : null;
  useEffect(() => {
    if (followed) navigate(followed, { replace: true });
  }, [followed]);
  const absent = useMark(state.open && !elsewhere ? step : null, `${run?.id}:${run?.index}:${path}`);

  useEffect(() => memory.write('tab', runKey, JSON.stringify(state.open && !run?.ended ? run : null)), [memory, runKey, run, state.open]);

  const keep = useCallback(
    (change: (now: Kept) => Kept) => {
      const next = change(kept);
      setKept(next);
      memory.write('kept', keptKey, JSON.stringify(next));
    },
    [kept, memory, keptKey],
  );

  const value = useMemo<GuideValue>(() => {
    const steps = guide?.steps ?? [];
    const here = screen + currentSearch();
    /** Shows a step and opens its screen; "seen" goes along, so the move is not taken for a click of the person. */
    const show = (to: Run, address: string | null) => {
      const seen = address ? screenOf(address) : path;
      setState({ seen, run: address ? { ...to, places: { ...to.places, [to.index]: address } } : to, open: true, empty: false, moved: false });
      if (address && address !== here) navigate(address);
    };
    const end = (of: Run) => {
      setState((s) => ({ ...s, run: { ...of, ended: true }, empty: false }));
      keep((k) => ({ ...k, done: [...new Set([...k.done, of.id])] }));
    };
    /** Where step i is: where it was last seen, or an earlier step of the same screen, or its own address. */
    const placeOf = (r: Run, i: number): string | null => {
      const to = steps[i];
      if (!to) return null;
      for (let j = i; j >= 0; j--) {
        const place = r.places[j];
        if (place && isOnScreen(to.at, place)) return steps[j]?.at === to.at ? place : tabbed(place, to.at);
      }
      return needsRecord(to) ? null : to.at;
    };
    return {
      guides,
      path,
      open: state.open,
      run,
      guide: run ? (guide ?? null) : null,
      step,
      elsewhere,
      absent,
      empty: state.empty,
      kept,
      start: (id) => {
        const first = guides.find((g) => g.id === id)?.steps[0];
        if (!first) return;
        if (!kept.welcomed) keep((k) => ({ ...k, welcomed: true }));
        show({ id, index: 0, places: {}, ended: false }, isAt(first.at, path) ? null : first.at);
      },
      next: () => {
        if (!run || !step) return;
        const to = steps[run.index + 1];
        if (!to) {
          end(run);
          return;
        }
        const left = elsewhere ? run : { ...run, places: { ...run.places, [run.index]: here } };
        const moved = { ...left, index: run.index + 1 };
        if (isAt(to.at, path)) {
          show(moved, null);
          return;
        }
        const address = placeOf(left, moved.index) ?? firstRecord(step, to);
        if (address) show(moved, address);
        else setState((s) => ({ ...s, empty: true }));
      },
      back: () => {
        if (!run || run.index === 0) return;
        const to = { ...run, index: run.index - 1 };
        const at = steps[to.index]?.at ?? '/';
        show(to, isAt(at, path) ? null : placeOf(to, to.index));
      },
      skip: () => {
        if (!run) return;
        const index = steps.findIndex((s, i) => i > run.index && !needsRecord(s));
        if (index < 0) end(run);
        else show({ ...run, index }, steps[index]?.at ?? null);
      },
      comeBack: () => {
        if (!run) return;
        // Without a place the record was never chosen, so the step that chooses it comes first.
        let index = run.index;
        while (index > 0 && !placeOf(run, index)) index--;
        show({ ...run, index }, placeOf(run, index));
      },
      toggle: () => setState((s) => ({ ...s, open: !s.open, run: run?.ended ? null : run })),
      close: () => setState((s) => ({ ...s, open: false, run: run?.ended ? null : run })),
      leave: () => setState((s) => ({ ...s, run: null, empty: false })),
      dismissWelcome: () => keep((k) => ({ ...k, welcomed: true })),
    };
  }, [guides, guide, run, step, elsewhere, absent, kept, keep, path, screen, state.open, state.empty]);

  return <GuideContext.Provider value={value}>{children}</GuideContext.Provider>;
}
