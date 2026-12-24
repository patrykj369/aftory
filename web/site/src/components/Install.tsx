// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How to install Aftory: the real commands from the install guide (deploy/guide/INSTALL.md §4),
// one copy button for all of them, and the way to the full guide and the code.
// Until the first release package exists it says so plainly instead of
// pointing at an empty release list.
import { useState } from 'react';
import { Check, Copy as CopyIcon } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import SplitTitle from './SplitTitle';
import { HAS_RELEASE, INSTALL_GUIDE_URL, RELEASES_URL, REPO_URL } from '../links';

export default function Install({ t, lang }: { t: Copy; lang: Lang }) {
  const I = t.install;
  const [copied, setCopied] = useState(false);
  const text = I.cmds.map(([c]) => c).join('\n');
  const copy = async () => {
    try { await navigator.clipboard.writeText(text); setCopied(true); window.setTimeout(() => setCopied(false), 1800); } catch { /* clipboard blocked: the commands stay selectable */ }
  };
  return (
    <section id="install" className="cover section install" aria-labelledby="install-title">
      <div className="wrap install__grid">
        <div className="section__intro">
          <SplitTitle id="install-title" text={I.title} />
          <p className="install__lead" data-reveal>{I.lead}</p>
          <p className="install__links" data-reveal>
            <a className="btn btn--primary" href={HAS_RELEASE ? RELEASES_URL : INSTALL_GUIDE_URL[lang]}>{HAS_RELEASE ? t.nav.download : I.guide}</a>
            <a className="btn btn--line" href={REPO_URL}>{I.repo}</a>
          </p>
        </div>
        <div className="term" data-reveal>
          <div className="term__bar">
            <span className="term__title">{I.label}</span>
            <button type="button" className="term__copy" onClick={copy} aria-live="polite">
              {copied ? <Check size={14} aria-hidden="true" /> : <CopyIcon size={14} aria-hidden="true" />} {copied ? I.copied : I.copy}
            </button>
          </div>
          <pre className="term__body" tabIndex={0} aria-label={I.label}><code>{I.cmds.map(([c, note]) => (
            <span className="term__line" key={c}><span className="term__note"># {note}</span>{'\n'}<span className="term__p" aria-hidden="true">$ </span>{c}{'\n'}</span>
          ))}</code></pre>
          {!HAS_RELEASE && <p className="term__pending">{I.pending}</p>}
        </div>
      </div>
    </section>
  );
}
