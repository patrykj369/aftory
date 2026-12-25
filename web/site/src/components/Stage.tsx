// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The layer behind the page on which the live 3D pictures are drawn, with the
// labels that belong to things in them. The code that draws (three.js and the
// set, src/stage) is a separate download that starts after the first paint, so
// the text is there at once and the lights come on when the picture is ready.
// Where live pictures are not possible, every section shows a still one.
import { useEffect, useLayoutEffect, useRef } from 'react';
import { Check } from 'lucide-react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import type { Show } from '../stage/show';
import { useLight } from '../theme';
import { giveUp, graphics, setMode, useMode } from '../stage/mode';
import { StatusIcon } from './Status';

const STATES = ['unknown', 'pending', 'fixed', 'affected', 'stale'] as const;
/** which installation a label names; the workstation has one below it and one above it */
const HOSTS = [['cloud', 0], ['server', 1], ['ws0', 2], ['ws', 2]] as const;
const SOCKETS: NodeState[] = ['fixed', 'affected', 'stale', 'unknown'];
const FINAL: NodeState[] = ['fixed', 'fixed', 'fixed', 'unknown'];
const FLEET: [string, number][] = [['f-cloud', 0], ['f-server', 1], ['f-ws', 3]];

/** The names on the screens in the set are drawn with the page's font. */
const fonts = () => Promise.race([
  // a browser may refuse to load fonts: the screens then use the next one
  Promise.allSettled(['400', '600', '800'].map((w) => document.fonts.load(`${w} 24px "Inter Variable"`, 'Aą0ż'))),
  new Promise((r) => setTimeout(r, 2500)),
]);

export default function Stage({ t }: { t: Copy }) {
  const host = useRef<HTMLDivElement | null>(null);
  const mode = useMode(), on = mode !== 'still', light = useLight();
  const d = t.days, f = t.fleet;

  useEffect(() => {
    const el = host.current;
    if (!on || !el) return;
    let show: Show | null = null, dead = false;
    const canvas = document.createElement('canvas');
    el.prepend(canvas);
    const start = async () => {
      try {
        const gl = graphics(canvas);
        if (!gl) { giveUp('no graphics card'); return; }
        const [{ Show: Live }] = await Promise.all([import('../stage/show'), fonts()]);
        if (dead) return;
        show = new Live(el, canvas, gl, t, giveUp, light);
        if (import.meta.env.DEV) (window as unknown as { stage: Show }).stage = show;
        await show.open();
        if (!dead) setMode('live');
      } catch (e) { show?.close(); if (!dead) giveUp(e instanceof Error ? e.message : 'the 3D code did not start'); }
    };
    // after the first paint
    const raf = requestAnimationFrame(() => setTimeout(() => { if (!dead) void start(); }, 0));
    return () => { dead = true; cancelAnimationFrame(raf); show?.close(); canvas.remove(); el.classList.remove('is-live'); };
  }, [on, t, light]);

  // the sections change their height with the mode: stay at the one being read
  const place = useRef<{ el: Element; mode: boolean } | null>(null);
  if (place.current && place.current.mode !== on && typeof document !== 'undefined') {
    const mid = window.innerHeight / 2;
    place.current.el = [...document.querySelectorAll('main > section')].find((s) => s.getBoundingClientRect().bottom > mid) ?? place.current.el;
  }
  useLayoutEffect(() => {
    if (place.current && place.current.mode !== on && window.scrollY > window.innerHeight) place.current.el.scrollIntoView({ behavior: 'instant', block: 'start' });
    place.current = { el: document.body, mode: on };
  }, [on]);

  if (!on) return null;
  return (
    <div className="stage" ref={host} aria-hidden="true">
      <div className="stage__tags">
        <p className="tag tag--rel mono" data-tag="rel">4.2.1</p>
        {HOSTS.map(([k, i]) => (
          <div key={k} className={`tag${k === 'ws0' ? ' tag--low' : ''}`} data-tag={k} data-st="">
            <b>{d.nodes[i]}</b> <span className="mono" data-ver>4.2.0</span>
            {STATES.map((s) => <span key={s} data-s={s} className={`tag__st is-${s}`} hidden><StatusIcon state={s} />{d.stamp[s]}</span>)}
          </div>
        ))}
        {SOCKETS.map((s, i) => <p key={i} className={`tag tag--low is-${s}`} data-tag={`n${i}`}><StatusIcon state={s} />{d.stamp[s]}</p>)}
        {t.features.campaign.items.map(([, s], i) => <p key={i} className={`tag is-${s}`} data-tag={`s${i}`}><StatusIcon state={s as NodeState} />{d.stamp[s]}</p>)}
        {t.verdict.proof.map(([s, name, word], i) => (
          <div key={i} className="tag light" data-tag={`v${i}`} data-st="" style={{ '--i': i } as React.CSSProperties}>
            <i>{[...new Set(['fixed', s])].map((x) => <span key={x} data-s={x} hidden><StatusIcon state={x as NodeState} size={48} /></span>)}</i>
            <b>{name}</b>
            {[...new Set([['fixed', t.verdict.proof[0]![2]], [s, word]].map((x) => x.join('|')))].map((x) => { const [st = '', w] = x.split('|'); return <em key={st} data-s={st} className={`is-${st}`} hidden>{w}</em>; })}
          </div>
        ))}
        {FLEET.map(([k, r]) => {
          const [, who, where, ver, st] = f.rows[r]!;
          return <div key={k} className="tag tag--host" data-tag={k}><b>{who}</b><span>{where}</span><span className={`tag__st is-${st}`}><StatusIcon state={st as NodeState} />{ver} · {d.stamp[st]}</span></div>;
        })}
        {Object.entries(t.install.services).map(([k, what], i) => <p key={k} className="tag svc" data-tag={`i${i}`} data-st=""><i>{k === 'migrate' && <Check size={14} strokeWidth={3} />}</i><b>{k}</b> <span>{what}</span></p>)}
        {FINAL.map((s, i) => <p key={i} className={`tag tag--low is-${s}`} data-tag={`f${i}`}><StatusIcon state={s} />{d.stamp[s]}</p>)}
      </div>
    </div>
  );
}
