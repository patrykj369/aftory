// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, type ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';

export type StepState = 'done' | 'current' | 'next';

/** One step of adding something that takes several records (docs/63 §16): every step is seen from the start, one is open. */
export function StepPanel({
  number,
  all,
  id,
  title,
  lead,
  state,
  saved,
  left = false,
  children,
}: {
  number: number;
  all: number;
  id: string;
  title: string;
  lead: string;
  state: StepState;
  saved?: ReactNode;
  /** Passed over: the person will come back to it. */
  left?: boolean;
  children: ReactNode;
}) {
  const { t } = useI18n();
  const heading = useRef<HTMLHeadingElement>(null);
  const before = useRef(state);
  // The next step takes the focus, so a keyboard or a screen reader goes on where the work goes on.
  useEffect(() => {
    if (state === 'current' && before.current !== 'current') heading.current?.focus();
    before.current = state;
  }, [state]);
  return (
    <section className={`panel add-step add-step--${state}`} aria-labelledby={id} aria-current={state === 'current' ? 'step' : undefined}>
      <div>
        <p className="hint">{t('add.step').replace('{n}', String(number)).replace('{all}', String(all))}</p>
        <div className="panel-head">
          <h2 id={id} ref={heading} tabIndex={-1}>
            {title}
          </h2>
          {state === 'done' && <span className={left ? 'status status-review' : 'status status-ok'}>{t(left ? 'add.leftForLater' : 'steps.done')}</span>}
        </div>
        {state !== 'done' && <p className="hint">{lead}</p>}
      </div>
      {state === 'done' && saved && <p>{saved}</p>}
      {state === 'current' && children}
    </section>
  );
}
