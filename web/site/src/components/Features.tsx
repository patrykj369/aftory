// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Colourful bento of product capabilities, each with a small live UI.
import type { Copy } from '../i18n';
import { spotlightHandlers, useInView, useTicker } from '../hooks/motion';
import { StatusIcon } from './Status';
import afiIdle from '../../../../assets/afi.svg';
import afiWink from '../../../../assets/mascot/afi-wink.svg';
import afiFocus from '../../../../assets/mascot/afi-focus.svg';

function ReleaseMini({ tick }: { tick: number }) {
  const full = ['c3a9f04e1b7d2a65', '7f10be93c2d48e01'];
  const n = (tick % 6) * 4 + 4;
  return (
    <div className="mini mini--release" aria-hidden="true">
      {full.map((h, i) => (
        <div key={h} className="mini__rel">
          <span className="mini__ver">4.2.1</span>
          <span className="mono">build-{431 + i}</span>
          <span className="mono mini__hash">sha256:{h.slice(0, Math.min(h.length, n))}<i className="caret" /></span>
        </div>
      ))}
      <span className="mini__neq">≠</span>
    </div>
  );
}

function EvidenceMini({ tick }: { tick: number }) {
  const rows = [
    ['runtime', 'a-app', '12:04', 'fixed'],
    ['pipeline', 'a-api', '11:58', 'pending'],
    ['manual', 'd-app', '11:40', 'unknown'],
    ['change', 'c-api', '11:22', 'affected'],
  ] as const;
  const show = (tick % 5) + 1;
  return (
    <ul className="mini mini--evidence" aria-hidden="true">
      {rows.slice(0, show).map(([k, n, time, s]) => (
        <li key={k + n}>
          <StatusIcon state={s} />
          <span className="mono">{n}</span>
          <span>{k}</span>
          <span className="mono mini__time">{time}</span>
        </li>
      ))}
    </ul>
  );
}

function TopologyMini() {
  const nodes = [[60, 40], [150, 30], [220, 70], [90, 110], [180, 120]] as const;
  return (
    <svg className="mini mini--topo" viewBox="0 0 280 150" aria-hidden="true">
      {nodes.map(([x, y], i) => (
        <line key={i} x1="140" y1="75" x2={x} y2={y} className={i === 4 ? 'edge edge--dash' : 'edge'} style={{ animationDelay: `${i * 0.3}s` }} />
      ))}
      <circle cx="140" cy="75" r="14" className="hub" />
      {nodes.map(([x, y], i) => (
        <circle key={`n${i}`} cx={x} cy={y} r="8" className={i === 4 ? 'tn tn--open' : 'tn'} style={{ animationDelay: `${i * 0.25}s` }} />
      ))}
    </svg>
  );
}

function PlannerMini({ tick }: { tick: number }) {
  const covered = [0, 4, 4, 5, 7][tick % 5]!;
  return (
    <div className="mini mini--plan" aria-hidden="true">
      <div className="mini__cells">
        {Array.from({ length: 7 }, (_, i) => <i key={i} className={i < covered ? 'on' : ''} />)}
      </div>
      <div className="mini__planmeta mono"><span>{covered}/7</span><span>{[0, 20, 20, 35, 50][tick % 5]} min</span></div>
    </div>
  );
}

function CampaignMini({ tick }: { tick: number }) {
  const rows = ['a-app', 'a-api', 'c-app', 'd-app'];
  const done = tick % 5;
  return (
    <ul className="mini mini--camp" aria-hidden="true">
      {rows.map((r, i) => (
        <li key={r} className={i < done ? 'done' : ''}><i />{r}</li>
      ))}
      <li className="lock">{done >= 4 ? '✓ verified closure' : '⨯ closure blocked · 1 unknown'}</li>
    </ul>
  );
}

function AgentMini({ tick }: { tick: number }) {
  const src = tick % 4 === 3 ? afiWink : tick % 4 === 1 ? afiFocus : afiIdle;
  return (
    <div className="mini mini--agent" aria-hidden="true">
      <img src={src} alt="" width={96} height={96} />
      <span className="mono">0 agents installed</span>
    </div>
  );
}

const tones = ['lime', 'mint', 'blue', 'sand', 'coral', 'ink'];

export default function Features({ t }: { t: Copy }) {
  const [ref, inView] = useInView<HTMLDivElement>();
  const tick = useTicker(1300, inView);
  const minis = [
    <ReleaseMini tick={tick} />, <EvidenceMini tick={tick} />, <TopologyMini />,
    <PlannerMini tick={tick} />, <CampaignMini tick={tick} />, <AgentMini tick={tick} />,
  ];
  return (
    <section id="features" className="section features" aria-labelledby="features-title">
      <div className="wrap">
        <div className="section__intro" data-reveal>
          <p className="eyebrow">{t.features.eyebrow}</p>
          <h2 id="features-title">{t.features.title}</h2>
        </div>
        <div className="bento" ref={ref}>
          {t.features.cards.map((c, i) => (
            <article key={c.tag} className={`bento__card tone--${tones[i]} bento__card--${i}`} data-reveal style={{ '--d': `${i * 70}ms` } as React.CSSProperties} {...spotlightHandlers()}>
              <div className="bento__inner">
                <p className="bento__tag mono">{c.tag}</p>
                <h3>{c.title}</h3>
                <p className="bento__body">{c.body}</p>
                <div className="bento__mini">{minis[i]}</div>
              </div>
            </article>
          ))}
        </div>
      </div>
    </section>
  );
}
