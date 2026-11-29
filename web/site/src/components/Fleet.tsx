// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "Everything about your instances, in one place": installations of every
// kind on the left (cloud, on-prem, cluster, workstation, one without access),
// Aftory in the middle, what it produces on the right. Evidence travels along
// the wires as small dots (SVG animateMotion, paused off screen, absent with
// reduced motion). The wires are measured from the real layout on resize only;
// nothing re-renders per frame. On narrow screens the three groups stack and
// the wires are not drawn.
import { useEffect, useRef, useState } from 'react';
import { Cloud, Container, FileCheck2, Laptop, Megaphone, ScanSearch, Server, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';
import AfiFigure from './AfiFigure';
import SplitTitle from './SplitTitle';

const KIND_ICON: Record<string, LucideIcon> = { cloud: Cloud, server: Server, cluster: Container, desk: Laptop };
const OUT_ICON: Record<string, LucideIcon> = { report: FileCheck2, campaign: Megaphone, gaps: ScanSearch };
const WIDE = '(min-width: 1100px)';
type Wires = { w: number; h: number; ins: string[]; outs: string[] };

export default function Fleet({ t }: { t: Copy }) {
  const f = t.fleet;
  const stage = useRef<HTMLDivElement | null>(null);
  const svg = useRef<SVGSVGElement | null>(null);
  const [wires, setWires] = useState<Wires | null>(null);
  const [motion, setMotion] = useState(false);

  useEffect(() => {
    const el = stage.current;
    if (!el) return;
    const mq = window.matchMedia(WIDE);
    setMotion(!window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    const calc = () => {
      if (!mq.matches) return setWires(null);
      const R = el.getBoundingClientRect();
      const hub = el.querySelector('.fl-hub')!.getBoundingClientRect();
      const mid = (b: DOMRect) => b.top + b.height / 2 - R.top;
      const hy = mid(hub), hl = hub.left - R.left, hr = hub.right - R.left;
      const curve = (x0: number, y0: number, x1: number, y1: number) => {
        const k = (x1 - x0) * 0.5;
        return `M${x0.toFixed(1)} ${y0.toFixed(1)} C${(x0 + k).toFixed(1)} ${y0.toFixed(1)} ${(x1 - k).toFixed(1)} ${y1.toFixed(1)} ${x1.toFixed(1)} ${y1.toFixed(1)}`;
      };
      const rows = Array.from(el.querySelectorAll('.fl-row')).map((r) => r.getBoundingClientRect());
      const outs = Array.from(el.querySelectorAll('.fl-out')).map((r) => r.getBoundingClientRect());
      setWires({
        w: R.width, h: R.height,
        ins: rows.map((b, i) => curve(b.right - R.left, mid(b), hl, hy + (i - (rows.length - 1) / 2) * 16)),
        outs: outs.map((b, i) => curve(hr, hy + (i - (outs.length - 1) / 2) * 22, b.left - R.left, mid(b))),
      });
    };
    const ro = new ResizeObserver(calc);
    ro.observe(el);
    mq.addEventListener('change', calc);
    calc();
    return () => { ro.disconnect(); mq.removeEventListener('change', calc); };
  }, [t]);

  // SMIL runs even when nobody looks: pause it off screen.
  useEffect(() => {
    const s = svg.current;
    if (!s || !('IntersectionObserver' in window)) return;
    const io = new IntersectionObserver(([e]) => { if (e?.isIntersecting) s.unpauseAnimations(); else s.pauseAnimations(); }, { rootMargin: '100px' });
    io.observe(s);
    return () => io.disconnect();
  }, [wires]);

  return (
    <section className="section fleet" id="fleet" aria-labelledby="fleet-title">
      <div className="wrap">
        <div className="section__intro">
          <SplitTitle id="fleet-title" text={f.title} />
          <p className="lead" data-reveal>{f.lead}</p>
        </div>

        <div className="fl-stage" ref={stage} data-reveal>
          {wires && (
            <svg ref={svg} className="fl-wires" viewBox={`0 0 ${wires.w.toFixed(0)} ${wires.h.toFixed(0)}`} aria-hidden="true">
              {wires.ins.map((d, i) => <path key={`i${i}`} d={d} className={`fl-wire fl-wire--${f.rows[i]![4]}`} />)}
              {wires.outs.map((d, i) => <path key={`o${i}`} d={d} className="fl-wire fl-wire--out" />)}
              {motion && wires.ins.map((d, i) => (
                <circle key={`di${i}`} r="3.5" className={`fl-dot fl-dot--${f.rows[i]![4]}`}>
                  <animateMotion dur="2.8s" begin={`${(i * 0.55).toFixed(2)}s`} repeatCount="indefinite" path={d} keyPoints="0;1" keyTimes="0;1" calcMode="spline" keySplines="0.45 0 0.55 1" />
                </circle>
              ))}
              {motion && wires.outs.map((d, i) => (
                <circle key={`do${i}`} r="3.5" className="fl-dot fl-dot--out">
                  <animateMotion dur="2.8s" begin={`${(1.4 + i * 0.5).toFixed(2)}s`} repeatCount="indefinite" path={d} keyPoints="0;1" keyTimes="0;1" calcMode="spline" keySplines="0.45 0 0.55 1" />
                </circle>
              ))}
            </svg>
          )}

          <div className="fl-col fl-col--in">
            <p className="fl-label mono">{f.inLabel}</p>
            <ul className="fl-rows">
              {f.rows.map(([kind, who, where, ver, s, src], i) => {
                const Icon = KIND_ICON[kind] ?? Server;
                return (
                  <li key={i} className="fl-row" style={{ transitionDelay: `${120 + i * 80}ms` }}>
                    <span className="fl-ico"><Icon size={18} strokeWidth={1.7} aria-hidden="true" /></span>
                    <span className="fl-who"><b>{who}</b><span>{where}</span></span>
                    <span className="fl-ver mono">{ver}</span>
                    <span className={`fl-st status--${s}`}><StatusIcon state={s as NodeState} size={13} /> {t.days.stamp[s]}</span>
                    <span className="fl-src mono">{src}</span>
                  </li>
                );
              })}
            </ul>
            <p className="fl-more mono">{f.more}</p>
          </div>

          <div className="fl-hub">
            <div className="fl-hub__afi" data-face="idle"><AfiFigure shadeId="flAfiShade" blink /></div>
            <p className="fl-hub__brand">aftory</p>
            <p className="fl-hub__rel mono">{f.hub.release} · {f.hub.total}</p>
            <div className="fl-bar" aria-hidden="true">
              {f.counts.map(([s, n]) => <i key={s} className={`fl-bar__s fl-bar__s--${s}`} style={{ flexGrow: n }} />)}
            </div>
            <ul className="fl-legend">
              {f.counts.map(([s, n]) => (
                <li key={s} className={`status--${s}`}><StatusIcon state={s as NodeState} size={13} /> <b>{n}</b> <span>{t.states[s as NodeState]}</span></li>
              ))}
            </ul>
            <p className="fl-hub__last mono">{f.hub.last}</p>
          </div>

          <div className="fl-col fl-col--out">
            <p className="fl-label mono">{f.outLabel}</p>
            {f.outs.map(([k, title, body], i) => {
              const Icon = OUT_ICON[k] ?? FileCheck2;
              return (
                <article key={k} className={`fl-out fl-out--${k}`} style={{ transitionDelay: `${500 + i * 100}ms` }}>
                  <span className="fl-ico fl-ico--out"><Icon size={18} strokeWidth={1.7} aria-hidden="true" /></span>
                  <div><h3>{title}</h3><p>{body}</p></div>
                </article>
              );
            })}
          </div>
        </div>
      </div>
    </section>
  );
}
