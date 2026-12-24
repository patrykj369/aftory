// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Four people ask about the same nine installations (those of the list above).
// Every installation is a light on a wire. Choosing a role opens no other view:
// the same lights change wires and line up by what that person needs to know, by
// state, by build, by whom to call or by what is still open. A wire carries light
// where every installation on it is verified. On arrival the roles change once by
// themselves and stop as soon as the reader takes one.
import { useEffect, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

/** customer, where it runs, state: the counts are those of the fleet section */
export const LIGHTS: readonly (readonly [who: string, place: 'cloud' | 'server' | 'desk' | 'cluster' | 'none', state: NodeState])[] = [
  ['A', 'cloud', 'fixed'], ['A', 'server', 'fixed'], ['B', 'server', 'affected'], ['B', 'cloud', 'fixed'], ['C', 'desk', 'stale'],
  ['C', 'cloud', 'fixed'], ['D', 'cluster', 'pending'], ['D', 'server', 'pending'], ['E', 'none', 'unknown'],
];
/** for each role the groups, from top to bottom, and the lights in them */
export const VIEWS: readonly (readonly (readonly number[])[])[] = [
  [[2], [6, 7, 4, 8], [0, 1, 3, 5]],
  [[0, 1, 3, 5, 4, 6, 7], [2], [8]],
  [[2, 3], [8], [4, 5, 6, 7], [0, 1]],
  [[0, 1, 3, 5], [2, 6, 7, 4, 8]],
];
const WIDE = { cols: 7, line: 146, head: 0, height: 650 }, PHONE = { cols: 4, line: 110, head: 50, height: 730 };

/** Where the groups and their lights stand: across in parts of the lane, heights in pixels, the free height shared out evenly. */
export function arrange(view: readonly (readonly number[])[], { cols, line, head, height }: typeof WIDE) {
  const lines = view.map((g) => Math.ceil(g.length / cols)), across = Math.min(cols, Math.max(...view.map((g) => g.length)));
  const free = (height - view.length * head - lines.reduce((a, b) => a + b, 0) * line) / (view.length + 1);
  const at: Record<number, { x: number; y: number }> = {}, groups: { y: number; wires: { x: number; y: number }[] }[] = [];
  let y = 0;
  view.forEach((g, k) => {
    y += free;
    g.forEach((id, i) => { at[id] = { x: (i % cols) / across, y: y + head + Math.floor(i / cols) * line }; });
    groups.push({ y, wires: Array.from({ length: lines[k]! }, (_, l) => ({ y: y + head + l * line, x: (Math.min(cols, g.length - l * cols) - 1) / across })) });
    y += head + lines[k]! * line;
  });
  return { at, groups };
}
const SPOTS = VIEWS.map((v) => ({ wide: arrange(v, WIDE), phone: arrange(v, PHONE) }));
const css = (o: Record<string, number>) => Object.fromEntries(Object.entries(o).map(([k, v]) => [`--${k}`, Math.round(v * 1e4) / 1e4])) as React.CSSProperties;
const FIRST = 1700, TURN = 1300;   // milliseconds until the first change of role by itself, and between the next ones

export default function Roles({ t }: { t: Copy }) {
  const R = t.roles;
  const [{ r, turn }, set] = useState({ r: 0, turn: 0 });   // the role, and 0 or 1 in turn, so that the motion starts afresh with every change
  const setR = (n: number) => set((s) => (s.r === n ? s : { r: n, turn: 1 - s.turn }));
  const board = useRef<HTMLDivElement | null>(null);
  const tabs = useRef<(HTMLButtonElement | null)[]>([]);
  const run = useRef(0);   // the timer of the round on arrival, below 0 once it is over
  const take = (n: number) => { window.clearTimeout(run.current); run.current = -1; setR(n); };

  useEffect(() => {
    const el = board.current;
    if (!el || run.current < 0) return;
    const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const io = new IntersectionObserver(([e]) => {
      if (!e?.isIntersecting) return;
      io.disconnect(); el.classList.add('is-in');
      if (calm || run.current < 0) return;
      const next = (n: number) => { run.current = n < VIEWS.length ? window.setTimeout(() => { setR(n); next(n + 1); }, n > 1 ? TURN : FIRST) : -1; };
      next(1);
    }, { threshold: 0.45 });
    io.observe(el);
    return () => { io.disconnect(); window.clearTimeout(run.current); };
  }, []);

  const onKey = (e: React.KeyboardEvent) => {
    const d = e.key === 'ArrowDown' || e.key === 'ArrowRight' ? 1 : e.key === 'ArrowUp' || e.key === 'ArrowLeft' ? -1 : 0;
    if (!d) return;
    e.preventDefault();
    const n = (r + d + VIEWS.length) % VIEWS.length;
    take(n); tabs.current[n]?.focus();
  };
  const name = (id: number) => { const [who, place, state] = LIGHTS[id]!; return `${R.customer} ${who}, ${R.places[place]}: ${R.words[state]}`; };
  const { wide, phone } = SPOTS[r]!;

  return (
    <section id="roles" className="roles cover cover--down" aria-labelledby="roles-title">
      <div className="wrap">
        <div className="roles__head">
          <SplitTitle id="roles-title" text={R.title} />
          <div data-reveal>
            <div className="roles__tabs" role="tablist" aria-label={R.title} onKeyDown={onKey}>
              <i aria-hidden="true" style={css({ n: r, col: r % 2, row: r >> 1 })} />
              {R.cards.map(({ role }, i) => (
                <button key={role} ref={(b) => { tabs.current[i] = b; }} type="button" role="tab" id={`role-tab-${i}`} aria-controls="role-pane" aria-selected={r === i} tabIndex={r === i ? 0 : -1} onClick={() => take(i)}>{role}</button>
              ))}
            </div>
            <p className="roles__q" aria-hidden="true">{R.cards.map(({ q }, i) => <span key={q} className={i === r ? 'is-on' : i < r ? 'was-on' : undefined}>{q}</span>)}</p>
          </div>
        </div>

        <div className="roles__board" ref={board} id="role-pane" role="tabpanel" tabIndex={0} aria-labelledby={`role-tab-${r}`} data-turn={turn} style={css({ h: WIDE.height, ph: PHONE.height })}>
          <div className="sr-only">
            <p>{R.cards[r]!.q}</p>
            <ul>{VIEWS[r]!.map((g, k) => { const [label, note] = R.cards[r]!.groups[k]!; return <li key={label}>{label}, {note}: {g.map(name).join('; ')}</li>; })}</ul>
          </div>
          <div aria-hidden="true">
            {VIEWS.map((view, v) => view.map((g, k) => {
              const [label, note] = R.cards[v]!.groups[k]!, w = SPOTS[v]!.wide.groups[k]!, p = SPOTS[v]!.phone.groups[k]!, lit = g.every((id) => LIGHTS[id]![2] === 'fixed') ? ' is-lit' : '';
              return (
                <div key={`${v}${k}`} className={`roles__group${v === r ? ' is-on' : ''}`} style={css({ k })}>
                  <p style={css({ y: w.y, py: p.y })}><b>{g.length}</b><span>{label}<small>{note}</small></span></p>
                  {w.wires.map((s) => <i key={`w${s.y}`} className={`is-wide${lit}`} style={css(s)} />)}
                  {p.wires.map((s) => <i key={`p${s.y}`} className={`is-phone${lit}`} style={css(s)} />)}
                </div>
              );
            }))}
            {/* first the glow that every light drags behind it, then the light itself */}
            {LIGHTS.flatMap(([who, place, state], id) => [2, 1, 0].map((late) => {
              const w = wide.at[id]!, p = phone.at[id]!;
              return (
                <div key={`${id}${late}`} className={late ? 'roles__light roles__light--trail' : 'roles__light'} data-state={state} style={css({ x: w.x, y: w.y, px: p.x, py: p.y, i: id, late })}>
                  <div><i>{late ? null : <StatusIcon state={state} size={30} />}</i>{late ? null : <span><b>{R.customer} {who}</b><small>{R.places[place]}</small><em>{R.words[state]}</em></span>}</div>
                </div>
              );
            }))}
          </div>
        </div>
      </div>
    </section>
  );
}
