// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState } from 'react';
import { GuideText } from '../guide/GuidePanel';
import { useGuide } from '../guide/GuideProvider';
import { topics, type Guide as GuideData } from '../guide/guides';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

/** Lower case and without accents, so "wydan" and "ocen" typed in a hurry find "wydań" and "oceń". */
const plain = (text: string) =>
  text
    .toLowerCase()
    .normalize('NFD')
    .replace(/\p{M}/gu, '')
    .replaceAll('ł', 'l');

/** Every instruction for the person's role (PSCP-128): to start on the real screens, or to read as a manual. */
export function Guide() {
  const { t, locale } = useI18n();
  const guide = useGuide();
  const [words, setWords] = useState('');
  if (!guide) return null;
  const wanted = plain(words).split(/\s+/).filter(Boolean);
  const matches = (g: GuideData) => {
    const text = plain([g.title, g.lead, ...g.steps.flatMap((s) => [s.title, s.body])].map((x) => x[locale]).join(' '));
    return wanted.every((w) => text.includes(w));
  };
  const found = guide.guides.filter(matches);
  return (
    <>
      <header className="page-header">
        <h1>{t('guide.title')}</h1>
        <p className="lead">{t('guide.lead')}</p>
      </header>
      <label className="field guide-search">
        <span>{t('guide.search')}</span>
        <input type="search" value={words} placeholder={t('guide.searchHint')} onChange={(e) => setWords(e.target.value)} />
      </label>
      {found.length === 0 && (
        <p className="hint" role="status">
          {t('guide.none')}
        </p>
      )}
      {topics.map((topic) => {
        const list = found.filter((g) => g.topic === topic);
        if (list.length === 0) return null;
        return (
          <section key={topic} className="panel" aria-labelledby={`guide-topic-${topic}`}>
            <h2 id={`guide-topic-${topic}`}>{t(`guide.topic.${topic}` as MessageKey)}</h2>
            <ul className="guide-list">
              {list.map((g) => (
                <GuideRow key={g.id} item={g} />
              ))}
            </ul>
          </section>
        );
      })}
    </>
  );
}

function GuideRow({ item }: { item: GuideData }) {
  const { t, locale } = useI18n();
  const guide = useGuide();
  if (!guide) return null;
  const done = guide.kept.done.includes(item.id);
  const going = guide.run?.id === item.id && !guide.run.ended;
  return (
    <li className="guide-list__item">
      <div className="guide-list__head">
        <div>
          <h3 id={`guide-${item.id}`}>{item.title[locale]}</h3>
          <p className="hint">{item.lead[locale]}</p>
        </div>
        <div className="guide-list__side">
          {done && <span className="status status-ok">{t('guide.passed')}</span>}
          <button
            type="button"
            className="button-secondary"
            aria-describedby={`guide-${item.id}`}
            onClick={() => (going ? guide.comeBack() : guide.start(item.id))}
          >
            {t(going ? 'guide.continue' : done ? 'guide.again' : 'guide.start')}
          </button>
        </div>
      </div>
      <details className="guide-list__steps">
        <summary>{t('guide.read')}</summary>
        <ol>
          {item.steps.map((s, i) => (
            <li key={i}>
              <strong>{s.title[locale]}</strong>
              <p>
                <GuideText text={s.body[locale]} />
              </p>
            </li>
          ))}
        </ol>
      </details>
    </li>
  );
}
