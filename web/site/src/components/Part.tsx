// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A section of the front page with a picture behind it. While the stage is live
// the section is pinned and the page's scroll moves the camera (src/stage);
// otherwise it is as tall as its text and shows a still of the same scene.
import type { ReactNode } from 'react';
import { BASE_URL } from '../base';
import { usePage } from '../page';
import { useMode } from '../stage/mode';
import { useLight } from '../theme';

/** The pictures without any writing on them; the others exist in both languages. */
const WORDLESS = ['hero', 'install', 'zero'];

/** A picture made from the live stage by scripts/stills.mjs. */
export function Still({ name, sizes = '100vw', eager = false }: { name: string; sizes?: string; eager?: boolean }) {
  const { lang } = usePage(), dir = `${useLight() ? 'light/' : ''}${WORDLESS.includes(name) ? 'any' : lang}`;
  const src = (shape: string, ext: string) => `${BASE_URL}stage/${dir}/${name}-${shape}.${ext}`;
  return (
    <picture className="still">
      <source media="(max-aspect-ratio: 20/21)" srcSet={src('tall', 'avif')} type="image/avif" />
      <source media="(max-aspect-ratio: 20/21)" srcSet={src('tall', 'webp')} type="image/webp" />
      <source srcSet={src('wide', 'avif')} type="image/avif" />
      <img src={src('wide', 'webp')} sizes={sizes} width={1600} height={900} alt="" loading={eager ? 'eager' : 'lazy'} decoding="async" fetchPriority={eager ? 'high' : 'auto'} />
    </picture>
  );
}

export default function Part({ name, still, scene, side = 'left', children }: {
  /** the part of the set (src/stage) */
  name: string;
  still?: string;
  /** what the picture shows, in words */
  scene?: string;
  side?: 'left' | 'right' | 'middle';
  children: ReactNode;
}) {
  const live = useMode() !== 'still';
  return (
    <div className={`part part--${name} part--${side}`} data-part={name}>
      <div className="part__pin">
        {!live && <Still name={still ?? name} eager={name === 'story'} />}
        {scene && <p className="sr-only">{scene}</p>}
        {children}
      </div>
    </div>
  );
}
