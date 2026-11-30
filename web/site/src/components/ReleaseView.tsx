// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Aftory's release view for one build, as live HTML laid on a rendered panel
// (Features / Release registry). The same release 4.2.1 exists as two builds;
// each panel shows its own digest and, later in the scene, the comparison
// with the other build. The data are the illustrative builds from the copy.
import type { Copy } from '../i18n';

export default function ReleaseView({ t, i }: { t: Copy; i: 0 | 1 }) {
  const r = t.features.release;
  const [build, digest] = t.features.builds[i]!;
  const [other] = t.features.builds[1 - i]!;
  return (
    <div className="rv">
      <div className="rv__bar">
        <span className="rv__dot" />
        <span className="mono">{r.app} / 4.2.1</span>
        <span className="rv__chip mono">{r.immutable}</span>
      </div>
      <div className="rv__body">
        <p className="rv__k">{r.title}</p>
        <p className="rv__ver">4.2.1</p>
        <p className="rv__build mono">{build}</p>
        <dl className="rv__dl">
          <div><dt>{r.digest}</dt><dd className="mono rv__dg">{digest}</dd></div>
          <div><dt>{r.sbom}</dt><dd>{r.sbomV}</dd></div>
        </dl>
      </div>
      <div className="rv__cmp">
        <span className="rv__neq">≠</span>
        <span><span className="mono">{r.compare} {other}</span><b>{r.differs}</b></span>
      </div>
    </div>
  );
}
