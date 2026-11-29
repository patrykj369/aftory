// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The product in four chapters, each with its own composition because each
// capability has a different shape: two builds that refuse to merge, an
// evidence record read like a document, a topology tree, a campaign that
// cannot close. Every chapter plays one short sequence when it enters the
// view (GSAP, once); the topology keeps sending small evidence pulses down its
// edges while it is on screen, and the campaign plays again on hover or click.
// After the chapters: the integrations as a band that runs across the whole
// page, and the three things Aftory never does. With reduced motion
// everything is simply there.
import { useRef } from 'react';
import { Cpu, Eye, FileJson, FileSignature, FileSpreadsheet, FileText, KeyRound, MousePointer2, Radar, Ticket, UserCheck, Users, Webhook, Workflow, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import { useMotion } from '../motion/useMotion';
import { Cube, projector } from './Iso';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

const rp = projector(52, 30, 250, 70);

function Builds({ f }: { f: Copy['features'] }) {
  return (
    <div className="fx-builds" aria-hidden="true">
      <svg viewBox="0 0 640 330" className="fx-builds__svg">
        <g className="fx-b fx-b--a"><Cube p={rp} b={{ id: 'a', x: -2.2, y: 0.6, z: 0, w: 2.6, d: 2.2, h: 0.7, tone: 'lime', label: '4.2.1', side: 'l' }} /></g>
        <g className="fx-b fx-b--b"><Cube p={rp} b={{ id: 'b', x: 2.8, y: -0.6, z: 0, w: 2.6, d: 2.2, h: 0.7, tone: 'glass', label: '4.2.1', side: 'l' }} /></g>
        <g className="fx-neq" transform="translate(300 262)"><circle r="26" /><path d="M-11 -5h22M-11 5h22M6 -15-6 15" /></g>
      </svg>
      <div className="fx-builds__ids">
        {f.builds.map(([b, h], i) => (
          <p key={b} className={`fx-id fx-id--${i}`}><span className="mono">{b}</span><code className="fx-hash" data-hash={h}>{h}</code></p>
        ))}
      </div>
    </div>
  );
}

function Record({ f }: { f: Copy['features'] }) {
  return (
    <div className="fx-rec" aria-hidden="true">
      <div className="fx-doc">
        <p className="fx-doc__head mono"><span>{f.record.title}</span><span className="fx-doc__id">EV-2026-00342</span></p>
        <dl>
          {f.record.rows.map(([k, val], i) => (
            <div key={k} className={`fx-row fx-row--${i}`}><dt>{k}</dt><dd className={i === f.record.rows.length - 1 ? 'fx-ok' : ''}>{i === f.record.rows.length - 1 && <StatusIcon state="fixed" />}{val}</dd></div>
          ))}
        </dl>
        <div className="fx-valid"><span className="mono">{f.record.valid}</span><i><b /></i></div>
        {f.record.notes.map((n, i) => (
          <p key={n} className={`fx-note fx-note--${i}`}><svg viewBox="0 0 120 40" preserveAspectRatio="none"><path className="fx-lead" d={i === 1 ? 'M0 20 H120' : 'M120 20 H0'} /></svg><span>{n}</span></p>
        ))}
      </div>
    </div>
  );
}

function Tree({ f }: { f: Copy['features'] }) {
  const X = [110, 320, 530, 755];
  return (
    <div className="fx-tree" aria-hidden="true">
      <svg viewBox="0 0 880 300" className="fx-tree__svg" preserveAspectRatio="xMidYMid meet">
        <path className="fx-edge fx-edge--root" d="M440 52 V96" />
        {X.map((x, i) => <path key={i} className={`fx-edge fx-edge--n fx-edge--${i}${i === 3 ? ' fx-edge--open' : ''}`} d={`M440 140 C440 190 ${x} 170 ${x} 222`} />)}
        <circle className="fx-pulse fx-pulse--root" r="4.5" cx="0" cy="0" />
        {X.map((_, i) => <circle key={i} className={`fx-pulse fx-pulse--n fx-pulse--${i} fx-pulse--${f.tree.nodes[i]![1]}`} r="4" cx="0" cy="0" />)}
      </svg>
      <p className="fx-tn fx-tn--root" style={{ left: '50%', top: '6%' }}><b>{f.tree.customer}</b></p>
      <p className="fx-tn fx-tn--inst" style={{ left: '50%', top: '38%' }}><b>{f.tree.install}</b><span className="mono">{f.tree.scope}</span></p>
      {f.tree.nodes.map(([n, s, why], i) => (
        <p key={n} className={`fx-tn fx-tn--node fx-tn--${s} fx-tn--n${i}`} style={{ left: `${(X[i]! / 880) * 100}%`, top: '80%' }}>
          <i className="fx-tn__ping" />
          <span className="fx-tn__name"><StatusIcon state={s as never} /> <b className="mono">{n}</b></span><span className="fx-tn__why">{why}</span>
        </p>
      ))}
    </div>
  );
}

function Campaign({ f }: { f: Copy['features'] }) {
  const c = f.campaign;
  const done = c.items.filter(([, s]) => s === 'fixed').length;
  return (
    <div className="fx-camp" aria-hidden="true">
      <p className="fx-camp__head"><span className="mono">{c.id}</span><b>{c.title}</b></p>
      <div className="fx-prog"><span className="fx-prog__t mono">{c.progress(done)}</span><i><b style={{ width: `${(done / c.items.length) * 100}%` }} /></i></div>
      <ul>
        {c.items.map(([n, s, why], i) => (
          <li key={n} className={`fx-task fx-task--${s}`} style={{ '--i': i } as React.CSSProperties}>
            <span className="fx-box"><StatusIcon state={s as never} /></span><b className="mono">{n}</b><span>{why}</span>
          </li>
        ))}
      </ul>
      <div className="fx-close">
        <span className="fx-close__btn">{c.close}</span>
        <MousePointer2 className="fx-cursor" size={22} strokeWidth={1.6} />
      </div>
      <p className="fx-lock">
        <svg viewBox="0 0 24 24" width="22" height="22"><rect x="5" y="10.5" width="14" height="10" rx="2.5" /><path className="fx-shackle" d="M8.5 10.5V8a3.5 3.5 0 0 1 7 0v2.5" /></svg>
        <span><b>{c.lock[0]}</b> {c.lock[1]}</span>
      </p>
    </div>
  );
}

const INTEGRATION_ICONS: LucideIcon[] = [FileJson, Radar, Workflow, Cpu, FileSpreadsheet, Webhook];
const PLANNED_ICONS: LucideIcon[] = [FileText, Ticket, FileSignature, Users];
const RULE_ICONS: Record<string, LucideIcon> = { read: Eye, keys: KeyRound, human: UserCheck };

/** The integrations as one band across the whole page, moving left to right; it pauses on hover and off screen.
 *  Four copies, so even a 3440 px window never sees the end of the track. */
function Integrations({ t }: { t: Copy }) {
  const sc = t.scope;
  const items = [
    ...sc.mvpItems.map((name, i) => ({ name, Icon: INTEGRATION_ICONS[i] ?? Webhook, planned: false })),
    ...sc.laterItems.map((name, i) => ({ name, Icon: PLANNED_ICONS[i] ?? FileText, planned: true })),
  ];
  const run = (copy: number) => items.map(({ name, Icon, planned }) => (
    <li key={`${copy}-${name}`} className={`intg__chip${planned ? ' is-planned' : ''}`} aria-hidden={copy > 0 || undefined}>
      <Icon size={18} strokeWidth={1.7} aria-hidden="true" /> {name}{planned && <em className="mono">{sc.planned}</em>}
    </li>
  ));
  return (
    <div className="intg" role="group" aria-label={sc.mvp}>
      <p className="wrap intg__label mono">{sc.mvp}</p>
      <div className="intg__band">
        <ul className="intg__track">{run(0)}{run(1)}{run(2)}{run(3)}</ul>
      </div>
    </div>
  );
}

export default function Features({ t }: { t: Copy }) {
  const ref = useRef<HTMLElement | null>(null);
  const f = t.features;
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = ref.current;
    if (!el) return;
    const mm = gsap.matchMedia();
    mm.add(MQ.motion, () => {
      const at = (sel: string) => el.querySelector(sel)!;
      const q = (sel: string) => Array.from(el.querySelectorAll(sel));
      const once = (trigger: Element, build: (tl: gsap.core.Timeline) => void) => {
        const tl = gsap.timeline({ paused: true, defaults: { ease: EASE.out } });
        build(tl);
        ScrollTrigger.create({ trigger, start: 'top 72%', once: true, onEnter: () => tl.play() });
      };
      // 1. Two builds with the same version slide together and refuse to merge.
      once(at('.ch--0'), (tl) => tl
        .from(q('.fx-b--a'), { x: -120, opacity: 0, duration: 0.8 }, 0)
        .from(q('.fx-b--b'), { x: 120, opacity: 0, duration: 0.8 }, 0)
        .to(q('.fx-b--a'), { x: 70, duration: 0.45, ease: 'power2.in' }, 0.9)
        .to(q('.fx-b--b'), { x: -70, duration: 0.45, ease: 'power2.in' }, 0.9)
        .to(q('.fx-b--a, .fx-b--b'), { x: 0, duration: 0.9, ease: 'elastic.out(1, 0.5)' }, 1.35)
        .from(q('.fx-neq'), { scale: 0, transformOrigin: '50% 50%', duration: 0.5, ease: EASE.pop }, 1.45)
        .from(q('.fx-id'), { opacity: 0, y: 10, duration: 0.4, stagger: 0.15 }, 1.6)
        .from(q('.fx-hash'), { duration: 1.1, stagger: 0.2, text: '' } as gsap.TweenVars, 1.7));
      // 2. The evidence record is written line by line; the notes point at what matters.
      once(at('.ch--1'), (tl) => tl
        .from(q('.fx-doc'), { y: 40, opacity: 0, rotate: -2, duration: 0.7 }, 0)
        .from(q('.fx-row'), { opacity: 0, x: -12, duration: 0.35, stagger: 0.1 }, 0.35)
        .from(q('.fx-valid b'), { scaleX: 0, transformOrigin: '0 50%', duration: 0.9, ease: EASE.inOut }, 1.1)
        .from(q('.fx-lead'), { drawSVG: '0%', duration: 0.5, stagger: 0.15 }, 1.2)
        .from(q('.fx-note span'), { opacity: 0, duration: 0.4, stagger: 0.15 }, 1.45));
      // 3. The topology grows top-down; the node without a source stays open. Then, while the
      // tree is on screen, evidence keeps arriving: a pulse runs down every edge and the node it
      // reaches answers with a ring in its colour; on the open edge the pulse fades halfway.
      const ch2 = at('.ch--2');
      const pulse = gsap.timeline({ paused: true, repeat: -1, repeatDelay: 1.6, defaults: { ease: 'none' } });
      const edge = (sel: string) => at(sel) as SVGPathElement;
      const along = (path: string, end = 1) => ({ motionPath: { path: edge(path), align: edge(path), alignOrigin: [0.5, 0.5] as [number, number], end } });
      pulse.set(q('.fx-pulse'), { opacity: 0 }, 0)
        .set(q('.fx-pulse--root'), { opacity: 1 }, 0)
        .to(q('.fx-pulse--root'), { ...along('.fx-edge--root'), duration: 0.45, ease: 'power1.in' }, 0)
        .to(q('.fx-pulse--root'), { opacity: 0, duration: 0.12 }, 0.42);
      [0, 1, 2, 3].forEach((i) => {
        const t0 = 0.55 + i * 0.12;
        const open = i === 3;
        pulse.set(q(`.fx-pulse--${i}`), { opacity: 1 }, t0)
          .to(q(`.fx-pulse--${i}`), { ...along(`.fx-edge--${i}`, open ? 0.55 : 1), duration: open ? 0.7 : 0.95, ease: open ? 'power1.out' : 'power1.inOut' }, t0)
          .to(q(`.fx-pulse--${i}`), { opacity: 0, duration: open ? 0.5 : 0.12 }, open ? t0 + 0.35 : t0 + 0.9);
        if (open) pulse.to(q('.fx-tn--n3 svg'), { keyframes: { rotate: [0, -16, 12, -8, 0] }, transformOrigin: '50% 50%', duration: 0.6 }, t0 + 0.8);
        else pulse.fromTo(q(`.fx-tn--n${i} .fx-tn__ping`), { scale: 1, opacity: 0.8 }, { scale: 1.3, opacity: 0, duration: 0.8, ease: 'power2.out' }, t0 + 0.92);
      });
      let built = false, visible = false;
      once(ch2, (tl) => tl
        .from(q('.fx-tn--root, .fx-tn--inst'), { opacity: 0, y: -14, duration: 0.45, stagger: 0.2 }, 0)
        .from(q('.fx-edge:not(.fx-edge--open)'), { drawSVG: '0%', duration: 0.6, stagger: 0.1, ease: EASE.inOut }, 0.3)
        .from(q('.fx-edge--open'), { opacity: 0, duration: 0.5 }, 0.7)
        .from(q('.fx-tn--node'), { opacity: 0, y: 16, duration: 0.45, stagger: 0.12 }, 0.75)
        .call(() => { built = true; if (visible) pulse.play(); }));
      ScrollTrigger.create({ trigger: ch2, start: 'top bottom', end: 'bottom top', onToggle: (self) => { visible = self.isActive; if (!built) return; if (visible) pulse.play(); else pulse.pause(); } });

      // 4. The campaign runs: tasks are confirmed one by one and the progress counts up, the
      // unknown node stays open, someone tries to close the campaign as verified, and the
      // close is refused and locked. Hovering or clicking the card plays it again.
      const ch3 = at('.ch--3');
      const prog = at('.fx-prog__t');
      const c = t.features.campaign;
      const fixedIdx = c.items.map(([, st], i) => (st === 'fixed' ? i : -1)).filter((i) => i >= 0);
      const unk = c.items.findIndex(([, st]) => st !== 'fixed');
      const tasks = q('.fx-task');
      const camp = gsap.timeline({ paused: true, defaults: { ease: EASE.out } });
      camp.call(() => { prog.textContent = c.progress(0); }, [], 0)
        .fromTo(q('.fx-camp'), { y: 30, opacity: 0 }, { y: 0, opacity: 1, duration: 0.6 }, 0)
        .fromTo(tasks, { opacity: 0, x: 18 }, { opacity: 1, x: 0, duration: 0.35, stagger: 0.1 }, 0.25)
        .fromTo(q('.fx-task .fx-box svg'), { scale: 0 }, { scale: 0, duration: 0.01 }, 0)
        .fromTo(q('.fx-prog b'), { scaleX: 0 }, { scaleX: 0, duration: 0.01 }, 0)
        .fromTo(q('.fx-close, .fx-lock'), { opacity: 0, y: 10 }, { opacity: 0, y: 10, duration: 0.01 }, 0);
      fixedIdx.forEach((i, k) => {
        const at0 = 0.95 + k * 0.42;
        camp.to(tasks[i]!.querySelector('svg'), { scale: 1, duration: 0.35, ease: EASE.pop, transformOrigin: '50% 50%' }, at0)
          .fromTo(tasks[i]!, { backgroundColor: 'rgba(157,219,180,0.16)' }, { backgroundColor: 'rgba(0,0,0,0.22)', duration: 0.7 }, at0)
          .to(q('.fx-prog b'), { scaleX: (k + 1) / fixedIdx.length, duration: 0.35, ease: EASE.inOut }, at0)
          .call(() => { prog.textContent = c.progress(k + 1); }, [], at0 + 0.1);
      });
      const tU = 0.95 + fixedIdx.length * 0.42 + 0.1;
      if (unk >= 0) {
        camp.to(tasks[unk]!.querySelector('svg'), { scale: 1, duration: 0.35, ease: EASE.pop, transformOrigin: '50% 50%' }, tU)
          .to(tasks[unk]!.querySelector('svg'), { keyframes: { rotate: [0, -14, 10, -6, 0] }, duration: 0.55 }, tU + 0.3)
          .to(tasks[unk]!, { borderColor: 'rgba(233,197,131,0.6)', duration: 0.4 }, tU + 0.3);
      }
      camp.to(q('.fx-close'), { opacity: 1, y: 0, duration: 0.4 }, tU + 0.5)
        .fromTo(q('.fx-cursor'), { opacity: 0, x: 90, y: 70 }, { opacity: 1, x: 0, y: 0, duration: 0.8, ease: EASE.inOut }, tU + 0.7)
        .to(q('.fx-close__btn'), { scale: 0.95, duration: 0.1, yoyo: true, repeat: 1, ease: 'power1.inOut' }, tU + 1.55)
        .to(q('.fx-cursor'), { scale: 0.85, duration: 0.1, yoyo: true, repeat: 1 }, tU + 1.55)
        .to(q('.fx-close__btn'), { keyframes: { x: [0, -8, 8, -5, 5, 0] }, borderColor: 'rgba(233,197,131,0.7)', color: '#e9c583', duration: 0.5 }, tU + 1.8)
        .to(q('.fx-lock'), { opacity: 1, y: 0, duration: 0.4 }, tU + 2)
        .fromTo(q('.fx-shackle'), { y: -3 }, { y: 0, duration: 0.25, ease: 'power2.in' }, tU + 2.25)
        .to(q('.fx-lock svg'), { keyframes: { rotate: [0, -12, 10, -6, 0] }, transformOrigin: '50% 70%', duration: 0.6 }, tU + 2.45)
        .to(q('.fx-cursor'), { opacity: 0, duration: 0.4 }, tU + 2.9);
      ScrollTrigger.create({ trigger: ch3, start: 'top 70%', once: true, onEnter: () => camp.play(0) });
      const box = at('.fx-camp') as HTMLElement;
      let lastRun = 0;
      const again = (force: boolean) => {
        const now = performance.now();
        if (camp.progress() === 0 || camp.isActive() || (!force && now - lastRun < 2500)) return;
        lastRun = now;
        camp.play(0);
      };
      const onEnter = (e: PointerEvent) => { if (e.pointerType === 'mouse') again(false); };
      const onClick = () => again(true);
      box.addEventListener('pointerenter', onEnter);
      box.addEventListener('click', onClick);
      return () => { box.removeEventListener('pointerenter', onEnter); box.removeEventListener('click', onClick); };
    });
    return () => mm.revert();
  }, [], true);

  const chapters = [<Builds f={f} />, <Record f={f} />, <Tree f={f} />, <Campaign f={f} />];
  return (
    <section id="features" className="features" ref={ref} aria-labelledby="features-title">
      <div className="wrap">
        <SplitTitle id="features-title" text={f.title} />
        {[0, 1, 2, 3].map((i) => {
          const c = f.chapters[i]!;
          return (
            <article key={i} className={`ch ch--${i}`}>
              <div className="ch__text">
                <h3>{c.title}</h3>
                <p>{c.body}</p>
              </div>
              <div className="ch__vis">{chapters[i]}</div>
            </article>
          );
        })}
      </div>
      <Integrations t={t} />
      <div className="wrap">
        <div className="fx-rules">
          <div className="fx-rules__intro">
            <h3>{t.scope.title}</h3>
            <p>{t.scope.lead}</p>
          </div>
          <ul className="fx-rules__list">
            {t.scope.rules.map(([k, h, b], i) => {
              const Icon = RULE_ICONS[k] ?? Eye;
              return (
                <li key={k} data-reveal style={{ '--d': `${i * 110}ms` } as React.CSSProperties}>
                  <span className="fx-rules__ico" aria-hidden="true"><Icon size={20} strokeWidth={1.8} />{k === 'keys' && <i />}</span>
                  <h4>{h}</h4>
                  <p>{b}</p>
                </li>
              );
            })}
          </ul>
        </div>
      </div>
    </section>
  );
}
