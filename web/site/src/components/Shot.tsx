// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A picture of the real interface, made by scripts/screens.mjs: a whole window, or one panel of it (close-…).
import { usePage } from '../page';
import screens from '../screens.json';

const WINDOW = { wide: [1920, 2400], tall: [780, 2480] }, PANEL = { wide: [1126, 1152], tall: [716, 1000] };

export default function Shot({ id, alt, first = false }: { id: keyof typeof screens; alt: string; first?: boolean }) {
  const { lang, root } = usePage();
  const { wide, tall } = id.startsWith('close-') ? PANEL : WINDOW;
  // the page is built before anybody's theme is known: both pictures are in it, the style sheet shows one and the browser
  // does not fetch the other
  return (
    <span className="shot">
      {['dark', 'light'].map((theme) => {
        const file = (shape: string) => `${root}product/${theme === 'light' ? 'light/' : ''}${id}-${lang}-${shape}.avif`;
        return (
          <picture key={theme} className={`on-${theme}`}>
            <source media="(max-width: 759px)" srcSet={file('tall')} width={tall[0]} height={tall[1]} />
            <img src={file('wide')} width={wide[0]} height={wide[1]} alt={alt} loading="lazy" fetchPriority={first ? 'high' : 'auto'} decoding="async" />
          </picture>
        );
      })}
    </span>
  );
}
