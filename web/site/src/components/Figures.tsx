// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Pictures for the articles, drawn from text and lines so that they stay sharp
// and speak both languages. Each one shows what the article says: the reporting
// deadlines on one line, a file replaced under a running process, the three files
// side by side, which side the software runs on, a list of versions against what
// was measured, and the questions an advisory answers. They move once when they appear, except the replaced file,
// whose three steps repeat. With reduced motion they show the main step.
import type { Copy } from '../i18n';

type Props = { t: Copy['blogPage'] };

function Clock({ t }: Props) {
  const c = t.clock;
  const marks: [string, string, string, string][] = [['0%', '0', c.zero, 'start'], ['20%', ...c.warn, ''], ['44%', ...c.note, ''], ['66%', '', c.fix, 'fix'], ['100%', ...c.report, 'end']];
  return (
    <div className="fig fig--clock">
      <i className="fig__line" /><i className="fig__line fig__line--late" />
      <ul>{marks.map(([at, big, small, kind], i) => (
        <li key={small} className={kind ? `is-${kind}` : undefined} style={{ '--at': at, '--i': i } as React.CSSProperties}>{big && <b>{big}</b>}<span>{small}</span></li>
      ))}</ul>
    </div>
  );
}

function Disk({ t }: Props) {
  const d = t.disk;
  return (
    <div className="fig fig--disk">
      <div className="fig__row">
        <p>{d.disk}<small className="fig__note">{d.copied}</small></p>
        <b className="fig__swap"><i>4.2.0</i><i>4.2.1</i></b>
      </div>
      <div className="fig__row">
        <p>{d.memory}<small className="fig__state"><i>{d.since}</i><i>{d.wait}</i></small></p>
        <b className="fig__swap fig__swap--late"><i>4.2.0</i><i>4.2.1</i></b>
      </div>
    </div>
  );
}

function Papers({ t }: Props) {
  return (
    <div className="fig fig--papers">
      {t.papers.map(([name, question, code], i) => (
        <div className="fig__sheet" key={name} style={{ '--i': i } as React.CSSProperties}>
          <b>{name}</b><span>{question}</span><code>{code}</code>
        </div>
      ))}
    </div>
  );
}

function Sides({ t }: Props) {
  const s = t.sides;
  return (
    <div className="fig fig--sides">
      <p className="fig__side">{s.there}</p><p className="fig__side fig__side--here">{s.here}</p>
      {s.cases.map(([name, there, here, verdict], i) => (
        <div className={`fig__case${i === 2 ? ' is-out' : ''}`} key={name} style={{ '--i': i } as React.CSSProperties}>
          <b>{name}</b>
          <div className={here ? 'is-linked' : undefined}><i>{there}</i>{here ? <i>{here}</i> : <i className="is-empty" />}</div>
          <span>{verdict}</span>
        </div>
      ))}
    </div>
  );
}

const MEASURED = ['is-same', 'is-other', 'is-unknown'];
function Versions({ t }: Props) {
  const v = t.versions;
  return (
    <div className="fig fig--versions">
      <p>{v.head.map((h) => <small key={h}>{h}</small>)}</p>
      {v.rows.map(([server, listed, measured], i) => (
        <p key={server} style={{ '--i': i } as React.CSSProperties}><span>{server}</span><b>{listed}</b><i className={MEASURED[i]}>{measured}</i></p>
      ))}
    </div>
  );
}

function Letter({ t }: Props) {
  return (
    <div className="fig fig--letter">
      {t.letter.map(([question, answer], i) => <p key={question} style={{ '--i': i } as React.CSSProperties}><span>{question}</span><b>{answer}</b></p>)}
    </div>
  );
}

const ALL: Record<string, (p: Props) => React.ReactNode> = { clock: Clock, disk: Disk, papers: Papers, sides: Sides, versions: Versions, letter: Letter };

export const figureNames = Object.keys(ALL);
export default function Figure({ name, t }: Props & { name: string }) {
  const F = ALL[name];
  return F ? <F t={t} /> : null;
}
