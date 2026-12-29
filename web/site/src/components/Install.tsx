// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How to install Aftory: the real commands from the install guide (deploy/guide/INSTALL.md §4),
// one copy button for all of them, and the way to the full guide and the code.
// Behind them stands a server (src/stage/studio.ts, `install`): the commands type
// themselves, and what each of them does happens there. The commands can be read
// and copied from the start; without the live picture they simply stand there.
// Until the first release package exists it says so plainly instead of pointing
// at an empty release list.
import { useEffect, useState, type CSSProperties } from 'react';
import { Check, Copy as CopyIcon } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import { HAS_RELEASE, INSTALL_GUIDE_URL, RELEASES_URL, REPO_URL } from '../links';
import { track } from '../stats';
import { useMode } from '../stage/mode';
import { setup } from '../stage/part';
import Part from './Part';

export default function Install({ t, lang }: { t: Copy; lang: Lang }) {
  const I = t.install, live = useMode() !== 'still', all = I.cmds.length + 1;
  const [copied, setCopied] = useState(false), [at, tell] = useState(all);
  useEffect(() => {
    if (!live) { tell(all); return; }
    tell(0); setup.tell = tell;
    return () => { setup.tell = null; };
  }, [live, all]);
  const copy = async () => {
    track('install-copy');
    try { await navigator.clipboard.writeText(I.cmds.map(([c]) => c).join('\n')); setCopied(true); window.setTimeout(() => setCopied(false), 1800); } catch { /* clipboard blocked: the commands stay selectable */ }
  };
  return (
    <section id="install" className="install" aria-labelledby="install-title">
      <Part name="install" scene={I.scene}>
        <div className="part__copy">
          <h2 id="install-title">{I.title}</h2>
          <p className="install__need">{I.need}</p>
          <ol className="cmds" aria-label={I.label}>
            {I.cmds.map(([c, note], i) => (
              <li key={c} className={i < at - 1 ? 'is-done' : i < at ? 'is-run' : undefined} style={{ '--n': c.length } as CSSProperties}>
                <code>{c}</code><span>{note}</span>
              </li>
            ))}
          </ol>
          <div className="install__more">
            <button type="button" className="btn btn--primary" onClick={copy}><span className="install__copy" aria-live="polite">{copied ? <Check size={16} aria-hidden="true" /> : <CopyIcon size={16} aria-hidden="true" />} {copied ? I.copied : I.copy}</span></button>
            <a className="btn btn--line" href={HAS_RELEASE ? RELEASES_URL : INSTALL_GUIDE_URL[lang]}>{HAS_RELEASE ? t.nav.download : I.guide}</a>
            <a className="btn btn--line" href={REPO_URL}>{I.repo}</a>
          </div>
          {!HAS_RELEASE && <p className="install__pending">{I.pending}</p>}
        </div>
      </Part>
    </section>
  );
}
