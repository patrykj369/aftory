// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Aftory views laid as live HTML on the rendered panels of the Features
// scenes (Evidence, Installed base, Campaigns). The data are the illustrative
// examples from the copy; the states follow the product's rules (a node
// without evidence stays unknown, closure stays blocked while one is unknown).
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { StatusIcon } from './Status';

export const EV_SIZE = { w: 760, h: 449 }, TOPO_SIZE = { w: 820, h: 449 }, CAMP_SIZE = { w: 480, h: 599 };

function Bar({ crumb, chip }: { crumb: string; chip?: string }) {
  return (
    <div className="rv__bar">
      <span className="rv__dot" />
      <span className="mono">{crumb}</span>
      {chip && <span className="rv__chip mono">{chip}</span>}
    </div>
  );
}

export function EvidenceView({ t }: { t: Copy }) {
  const r = t.features.record;
  return (
    <div className="pv pv--ev">
      <Bar crumb={`${t.features.chapters[1]!.tag} / EV-20931`} chip={r.valid} />
      <div className="pv__body">
        <p className="pv__title">{r.title}</p>
        <dl className="pv__rec">
          {r.rows.map(([k, v], i) => (
            <div key={k} className={i === r.rows.length - 1 ? 'is-ok' : undefined} style={{ '--i': i } as React.CSSProperties}>
              <dt>{k}</dt>
              <dd>{i === r.rows.length - 1 && <StatusIcon state="fixed" />}{v}</dd>
            </div>
          ))}
        </dl>
      </div>
    </div>
  );
}

export function TopologyView({ t }: { t: Copy }) {
  const tr = t.features.tree;
  return (
    <div className="pv pv--topo">
      <Bar crumb={`${t.features.chapters[2]!.tag} / ${tr.customer}`} chip={tr.scope} />
      <div className="pv__body">
        <p className="pv__title">{tr.customer} <span className="pv__sub">/ {tr.install}</span></p>
        <ul className="pv__nodes">
          {tr.nodes.map(([n, s, why]) => (
            <li key={n} className={`pv__node pv__node--${s}`}>
              <span className="pv__nn"><StatusIcon state={s as NodeState} /><b className="mono">{n}</b></span>
              <span className="pv__st">{t.days.stamp[s]}</span>
              <span className="pv__why">{why}</span>
            </li>
          ))}
        </ul>
      </div>
    </div>
  );
}

export function CampaignView({ t }: { t: Copy }) {
  const c = t.features.campaign;
  const ok = c.items.filter(([, s]) => s === 'fixed').length;
  return (
    <div className="pv pv--camp">
      <Bar crumb={c.id} />
      <div className="pv__body">
        <p className="pv__title">{c.title}</p>
        <p className="pv__prog"><span style={{ '--v': ok / c.items.length } as React.CSSProperties} /><em>{c.progress(ok)}</em></p>
        <ul className="pv__items">
          {c.items.map(([n, s, why]) => (
            <li key={n} className={`pv__item pv__item--${s}`}>
              <StatusIcon state={s as NodeState} />
              <span><b className="mono">{n}</b><em>{why}</em></span>
            </li>
          ))}
        </ul>
        <div className="pv__close">
          <button type="button" disabled tabIndex={-1}>{c.close}</button>
          <p><b>{c.lock[0]}</b> {c.lock[1]}</p>
        </div>
      </div>
    </div>
  );
}

// the live label on the release module's face: version, build and digest
export const MOD_SIZE = { w: 694, h: 200 };
export function ModuleLabel({ t, i = 0 }: { t: Copy; i?: number }) {
  const [build, digest] = t.features.builds[i]!;
  return (
    <div className="ml">
      <p className="ml__v"><span className="mono">{t.features.release.title}</span><b>4.2.1</b></p>
      <p className="ml__id mono"><span>{build}</span><span>{digest}</span></p>
    </div>
  );
}
