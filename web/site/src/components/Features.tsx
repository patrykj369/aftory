// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The product in four scenes, each a lit set rendered in Blender and scrubbed
// by scrolling (see Scene), with Aftory's own views as live HTML laid on the
// rendered panels (no interface text in textures):
//   Release registry  release 4.2.1 as two builds on two panels
//   Evidence          the evidence record, its source a customer's server
//   Installed base    four nodes in the set, the topology on the panel
//   Campaigns         the campaign view; one installation sends nothing
// After them: the three things Aftory never does.
import { Eye, KeyRound, UserCheck, type LucideIcon } from 'lucide-react';
import type { Copy } from '../i18n';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';
import Scene from '../cinema/Scene';
import ReleaseView from './ReleaseView';
import { EvidenceView, TopologyView, CampaignView, EV_SIZE, TOPO_SIZE, CAMP_SIZE, ModuleLabel, MOD_SIZE } from './PanelViews';
import buildsData from '../cinema/builds.json';
import evidenceData from '../cinema/evidence.json';
import nodesData from '../cinema/nodes.json';
import campaignData from '../cinema/campaign.json';

const RULE_ICONS: Record<string, LucideIcon> = { read: Eye, keys: KeyRound, human: UserCheck };
type St = 'fixed' | 'affected' | 'stale' | 'unknown' | 'pending';
// the seals in the installed-base scene, socket by socket (render/feat_nodes.py STATES)
const NODE_STATES: St[] = ['fixed', 'affected', 'stale', 'unknown'];

function Chapter({ c }: { c: { tag: string; title: string; body: string } }) {
  return (
    <>
      <p className="scene__tag mono">{c.tag}</p>
      <h3>{c.title}</h3>
      <p>{c.body}</p>
    </>
  );
}

export default function Features({ t }: { t: Copy }) {
  const f = t.features;
  const ch = f.chapters;
  return (
    <section id="features" className="features" aria-labelledby="features-title">
      <div className="features__intro wrap">
        <SplitTitle id="features-title" text={f.title} />
      </div>

      <Scene name="builds" data={buildsData} side="tl" tall={230} aria={f.scenes[0]!} labels={[]} screens={[
        { key: 'A', w: 664, h: 400, node: <ReleaseView t={t} i={0} /> },
        { key: 'B', w: 664, h: 400, node: <ReleaseView t={t} i={1} /> },
      ]}>
        <Chapter c={ch[0]!} />
      </Scene>

      <Scene name="evidence" data={evidenceData} side="bl" tall={230} aria={f.scenes[1]!} labels={[]} screens={[
        { key: 'A', ...EV_SIZE, node: <EvidenceView t={t} /> },
        { key: 'M', ...MOD_SIZE, node: <ModuleLabel t={t} /> },
      ]}>
        <Chapter c={ch[1]!} />
      </Scene>

      <Scene name="nodes" data={nodesData} side="tl" tall={230} aria={f.scenes[2]!} labels={NODE_STATES.map((s, i) => ({
        key: `n${i}`, className: `lbl-node lbl-node--top lbl-node--${s}`, from: 0.3 + i * 0.1,
        node: <span className="lbl-node__n"><StatusIcon state={s} /><b>{t.days.stamp[s]}</b></span>,
      }))} screens={[
        { key: 'A', ...TOPO_SIZE, node: <TopologyView t={t} /> },
        { key: 'M', ...MOD_SIZE, node: <ModuleLabel t={t} /> },
      ]}>
        <Chapter c={ch[2]!} />
      </Scene>

      <Scene name="campaign" data={campaignData} side="tl" tall={230} aria={f.scenes[3]!} labels={f.campaign.items.map(([n, s], i) => ({
        key: `s${i}`, className: `lbl-node lbl-node--top lbl-node--${s}`, from: i < 3 ? 0.2 + i * 0.13 : 0.6,
        node: <span className="lbl-node__n"><StatusIcon state={s as St} /><b className="mono">{n}</b></span>,
      }))} screens={[
        { key: 'A', ...CAMP_SIZE, node: <CampaignView t={t} /> },
      ]}>
        <Chapter c={ch[3]!} />
      </Scene>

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
