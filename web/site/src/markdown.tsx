// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The small part of Markdown that the texts of this site use: headings, lists,
// tables, code blocks, links, bold and inline code. It builds React elements,
// so no HTML from a text file ever reaches the page.
import { Fragment, type ReactNode } from 'react';

export const slug = (s: string) => s.toLowerCase().replace(/ł/g, 'l').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');

/** `[text](address)`, `<https://address>`, `**bold**` and `` `code` ``. */
export function inline(text: string, link: (href: string) => string = (h) => h): ReactNode[] {
  const out: ReactNode[] = [];
  const re = /\[([^\]]+)\]\(([^)]+)\)|<(https?:\/\/[^>]+)>|\*\*([^*]+)\*\*|`([^`]+)`/g;
  let last = 0, m: RegExpExecArray | null, k = 0;
  while ((m = re.exec(text))) {
    if (m.index > last) out.push(text.slice(last, m.index));
    if (m[4]) out.push(<strong key={k++}>{m[4]}</strong>);
    else if (m[5]) out.push(<code key={k++}>{m[5]}</code>);
    else {
      const href = link(m[2] ?? m[3]!);
      out.push(<a key={k++} href={href} {...(href.startsWith('http') ? { target: '_blank', rel: 'noopener noreferrer' } : {})}>{m[1] ?? m[3]}</a>);
    }
    last = m.index + m[0].length;
  }
  if (last < text.length) out.push(text.slice(last));
  return out;
}

/** Blocks are separated by empty lines, except inside a ``` code block. */
function blocksOf(md: string): string[] {
  const out: string[][] = [[]];
  let code = false;
  for (const row of md.replace(/\r\n/g, '\n').split('\n')) {
    if (row.startsWith('```')) code = !code;
    if (row.trim() === '' && !code) out.push([]);
    else out[out.length - 1]!.push(row.trimEnd());
  }
  // a comment, such as the licence line of the file, is not part of the text
  return out.filter((b) => b.length > 0).map((b) => b.join('\n')).filter((b) => !/^<!--[\s\S]*-->$/.test(b));
}

const cells = (row: string) => row.replace(/^\||\|$/g, '').split('|').map((c) => c.trim());

/** `figure(name)` draws the block `![name]` that stands alone in a text. */
export function markdown(md: string, opts: { link?: (href: string) => string; figure?: (name: string) => ReactNode } = {}): ReactNode[] {
  const line = (s: string) => inline(s, opts.link);
  const blocks = blocksOf(md);
  return blocks.map((b, i) => {
    if (b.startsWith('### ')) return <h3 key={i} id={slug(b.slice(4))}>{line(b.slice(4))}</h3>;
    if (b.startsWith('## ')) return <h2 key={i} id={slug(b.slice(3))}>{line(b.slice(3))}</h2>;
    const pic = /^!\[([a-z-]+)\]$/.exec(b);
    if (pic) return <Fragment key={i}>{opts.figure?.(pic[1]!)}</Fragment>;
    if (b.startsWith('```')) return <pre key={i} tabIndex={0}><code>{b.replace(/^```\w*\n|\n?```$/g, '')}</code></pre>;
    const rows = b.split('\n');
    if (rows.every((r) => r.startsWith('- '))) return <ul key={i}>{rows.map((r, j) => <li key={j}>{line(r.slice(2))}</li>)}</ul>;
    if (rows.every((r) => /^\d+\. /.test(r))) return <ol key={i}>{rows.map((r, j) => <li key={j}>{line(r.replace(/^\d+\. /, ''))}</li>)}</ol>;
    if (rows[0]!.startsWith('|')) {
      const [head, , ...body] = rows;
      return (
        <div className="table" key={i} tabIndex={0} role="group">
          <table>
            <thead><tr>{cells(head!).map((c, j) => <th key={j} scope="col">{line(c)}</th>)}</tr></thead>
            <tbody>{body.map((r, j) => <tr key={j}>{cells(r).map((c, n) => <td key={n}>{line(c)}</td>)}</tr>)}</tbody>
          </table>
        </div>
      );
    }
    return <p key={i}>{line(rows.join(' '))}</p>;
  });
}
