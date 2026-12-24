// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What the forty days come to: the fix is published on three installations of
// three and confirmed on one. The two counts stand over the hall of the story
// (src/stage/hall.ts), with a light over each installation. As the section comes
// into place the days are told once more: all three lights are on and the counts
// are equal, then two lights go out and the sign between the counts is struck
// through. Without the live picture it shows how that ends, over a still one.
import { useEffect, useState } from 'react';
import type { Copy } from '../i18n';
import type { NodeState } from '../demo/ledger';
import { verdict } from '../stage/part';
import { useMode } from '../stage/mode';
import Part from './Part';
import Rolling from './Rolling';
import { StatusIcon } from './Status';

export default function Statement({ t }: { t: Copy }) {
  const live = useMode() !== 'still', { pub, conf, of, proof } = t.verdict;
  const end = proof.filter(([s]) => s === 'fixed').length;
  const [n, tell] = useState(end);
  useEffect(() => {
    if (!live) { tell(end); return; }
    verdict.tell = tell;
    return () => { verdict.tell = null; };
  }, [live, end]);

  return (
    <section className="verdict" aria-labelledby="verdict-title">
      <Part name="verdict" side="middle">
        <h2 id="verdict-title" className="verdict__sum" aria-label={`${pub} ${of}/${of} ≠ ${conf} ${end}/${of}`}>
          <span aria-hidden="true">{pub}<b>{of}<i>/{of}</i></b></span>
          <svg viewBox="0 0 100 100" className={n < of ? 'is-cut' : undefined} aria-hidden="true"><path d="M12 37h76M12 63h76" /><path d="M69 8 31 92" pathLength={1} /></svg>
          <span aria-hidden="true">{conf}<b><Rolling text={String(n)} /><i>/{of}</i></b></span>
        </h2>
        {/* the live picture has these three as lights over the installations */}
        <ul className={live ? 'sr-only' : 'verdict__list'}>
          {proof.map(([s, name, word]) => <li key={name} className={`is-${s}`}><StatusIcon state={s as NodeState} size={live ? 16 : 34} /><b>{name}</b> <span>{word}</span></li>)}
        </ul>
      </Part>
    </section>
  );
}
