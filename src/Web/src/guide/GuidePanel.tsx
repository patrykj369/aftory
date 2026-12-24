// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The guide beside the screen (PSCP-128): the step in hand, or the instructions for the screen in view.
import { useEffect, useRef } from 'react';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { useGuide } from './GuideProvider';
import { isOnScreen, pieces } from './guides';

/** A text of the guide, with names of buttons as they are written on the buttons. */
export function GuideText({ text }: { text: string }) {
  const { t } = useI18n();
  return pieces(text, (key) => t(key as MessageKey)).map((p, i) => (p.label ? <strong key={i}>{p.text}</strong> : <span key={i}>{p.text}</span>));
}

/** Button in the top bar; the page of all instructions does without it. */
export function GuideToggle() {
  const { t } = useI18n();
  const guide = useGuide();
  if (!guide || guide.path === '/guide') return null;
  return (
    <button type="button" className="guide-toggle" aria-expanded={guide.open} aria-controls={guide.open ? 'guide-panel' : undefined} onClick={guide.toggle}>
      {t('guide.button')}
    </button>
  );
}

export function GuidePanel() {
  const { t } = useI18n();
  const guide = useGuide();
  const open = guide?.open ?? false;
  const runId = guide?.run?.id;
  const heading = useRef<HTMLHeadingElement>(null);
  const wasOpen = useRef<boolean | null>(null);
  // Opening the guide or starting another one moves the focus here; a step keeps it on the button just pressed, and a
  // guide that goes on after a reload leaves it alone.
  useEffect(() => {
    if (open && wasOpen.current !== null) heading.current?.focus({ preventScroll: true });
    else if (wasOpen.current) document.querySelector<HTMLElement>('.guide-toggle')?.focus({ preventScroll: true });
    wasOpen.current = open;
  }, [open, runId]);
  if (!guide?.open) return null;
  return (
    <aside
      id="guide-panel"
      className="guide"
      aria-labelledby="guide-panel-title"
      onKeyDown={(e) => {
        if (e.key === 'Escape') guide.close();
      }}
    >
      <div className="guide__head">
        <h2 id="guide-panel-title" ref={heading} tabIndex={-1}>
          <GuideTitle />
        </h2>
        <button type="button" className="guide__close" aria-label={t('guide.close')} onClick={guide.close} />
      </div>
      {guide.run ? <RunView /> : <ScreenView />}
    </aside>
  );
}

function GuideTitle() {
  const { t, locale } = useI18n();
  const guide = useGuide();
  return <>{guide?.guide?.title[locale] ?? t('guide.title')}</>;
}

/** Instructions that pass through the screen in view. */
function ScreenView() {
  const { t, locale } = useI18n();
  const guide = useGuide();
  if (!guide) return null;
  const here = guide.guides.filter((g) => g.steps.some((s) => isOnScreen(s.at, guide.path)));
  return (
    <div className="guide__body">
      {here.length > 0 ? (
        <>
          <h3>{t('guide.here')}</h3>
          <ul className="guide__choices">
            {here.map((g) => (
              <li key={g.id}>
                <button type="button" className="guide__choice" onClick={() => guide.start(g.id)}>
                  <strong>{g.title[locale]}</strong>
                  <span>{g.lead[locale]}</span>
                </button>
              </li>
            ))}
          </ul>
        </>
      ) : (
        <p className="hint">{t('guide.noneHere')}</p>
      )}
      <p>
        <Link href="/guide">{t('guide.all')}</Link>
      </p>
    </div>
  );
}

function RunView() {
  const { t, locale } = useI18n();
  const value = useGuide();
  if (!value?.run || !value.guide) return null;
  const { run, guide, step } = value;
  const then = value.guides.find((g) => g.id === guide.then);

  if (!step) {
    return (
      <div className="guide__body" aria-live="polite">
        <h3>{t('guide.doneTitle')}</h3>
        <p>{t('guide.doneBody').replace('{title}', guide.title[locale])}</p>
        {then && (
          <div className="guide__then">
            <p className="hint">{t('guide.then')}</p>
            <button type="button" className="guide__choice" onClick={() => value.start(then.id)}>
              <strong>{then.title[locale]}</strong>
              <span>{then.lead[locale]}</span>
            </button>
          </div>
        )}
        <div className="guide__actions">
          <button type="button" className="button-secondary" onClick={value.leave}>
            {t('guide.other')}
          </button>
        </div>
      </div>
    );
  }

  const last = run.index === guide.steps.length - 1;
  return (
    <div className="guide__body">
      <div className="guide__step" aria-live="polite">
        <p className="hint">
          {t('guide.stepOf')
            .replace('{n}', String(run.index + 1))
            .replace('{all}', String(guide.steps.length))}
        </p>
        <h3>{step.title[locale]}</h3>
        <p>
          <GuideText text={step.body[locale]} />
        </p>
        {value.elsewhere && (
          <p className="guide__note">
            {t('guide.elsewhere')}{' '}
            <button type="button" className="link-button" onClick={value.comeBack}>
              {t('guide.return')}
            </button>
          </p>
        )}
        {value.absent && !value.elsewhere && <p className="guide__note">{t('guide.absent')}</p>}
        {value.empty && (
          <p className="guide__note">
            {t('guide.empty')}{' '}
            <button type="button" className="link-button" onClick={value.skip}>
              {t('guide.skip')}
            </button>
          </p>
        )}
      </div>
      <div className="guide__actions">
        <button type="button" className="button-secondary" disabled={run.index === 0} onClick={value.back}>
          {t('guide.back')}
        </button>
        <button type="button" className="button-primary" onClick={value.next}>
          {t(last ? 'guide.finish' : 'guide.next')}
        </button>
      </div>
      <ol className="guide__steps" aria-label={t('guide.steps')}>
        {guide.steps.map((s, i) => (
          <li key={i} className={i < run.index ? 'is-done' : undefined} aria-current={i === run.index ? 'step' : undefined}>
            {s.title[locale]}
          </li>
        ))}
      </ol>
      <p className="guide__other">
        <button type="button" className="link-button" onClick={value.leave}>
          {t('guide.other')}
        </button>
      </p>
    </div>
  );
}

/** Invitation for somebody who is here for the first time; it does not come back once answered. */
export function GuideWelcome() {
  const { t } = useI18n();
  const guide = useGuide();
  if (!guide || guide.kept.welcomed || guide.open) return null;
  return (
    <section className="panel guide-welcome" aria-labelledby="guide-welcome-title">
      <div>
        <h2 id="guide-welcome-title">{t('guide.welcome')}</h2>
        <p className="hint">
          <GuideText text={t('guide.welcomeLead')} />
        </p>
      </div>
      <div className="guide__actions">
        <button type="button" className="button-primary" onClick={() => guide.start('tour')}>
          {t('guide.welcomeStart')}
        </button>
        <button type="button" className="button-secondary" onClick={guide.dismissWelcome}>
          {t('guide.welcomeLater')}
        </button>
      </div>
    </section>
  );
}
