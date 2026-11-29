// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Heading that reveals word by word when it scrolls into view.
import { Fragment } from 'react';

export default function SplitTitle({ id, text, as: Tag = 'h2', className = '' }: { id?: string; text: string; as?: 'h2' | 'p'; className?: string }) {
  const words = text.split(' ');
  return (
    <Tag id={id} className={`split ${className}`} data-split aria-label={text}>
      {words.map((w, i) => (
        <Fragment key={i}>
          <span className="split__w" aria-hidden="true"><span style={{ transitionDelay: `${i * 55}ms` }}>{w}</span></span>
          {i < words.length - 1 ? ' ' : null}
        </Fragment>
      ))}
    </Tag>
  );
}
