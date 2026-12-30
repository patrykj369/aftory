// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import * as alertApi from '../api/alerts';
import { alertPriorities, deadlineSteps, type AlertPriority, type DeadlineStep, type ResponseTarget, type ResponseTargetsView } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';

export type ResponseTargetsClient = Pick<typeof alertApi, 'getResponseTargets' | 'setResponseTargets'>;

type Hours = Record<AlertPriority, Record<DeadlineStep, string>>;

const field = (step: DeadlineStep) => `${step}Hours` as const;

/** A starting point to change, never applied by itself. */
const suggested: Hours = {
  immediate: { acknowledge: '4', assess: '24', close: '168' },
  high: { acknowledge: '24', assess: '72', close: '720' },
  normal: { acknowledge: '72', assess: '336', close: '2160' },
};

/** How long the organisation gives itself to acknowledge, assess and close an alert (PSCP-148, docs/102 §1). */
export function ResponseTargets({ tenant, client = alertApi }: { tenant: Membership; client?: ResponseTargetsClient }) {
  const { t, tn } = useI18n();
  const [saved, setSaved] = useState<ResponseTargetsView | 'failed' | null>(null);
  const [hours, setHours] = useState<Hours | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ role: 'status' | 'alert'; text: string } | null>(null);
  const canEdit = hasAnyRole(tenant, 'administrator');

  useEffect(() => {
    const controller = new AbortController();
    client.getResponseTargets(tenant.tenantId, controller.signal).then(setSaved, () => !controller.signal.aborted && setSaved('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const time = (value: number) => (value % 24 === 0 && value > 24 ? tn('deadlines.days', value / 24) : t('deadlines.hours').replace('{n}', String(value)));
  const edit = (view: ResponseTargetsView) => {
    setMessage(null);
    setHours(
      view.items.length === 0
        ? suggested
        : (Object.fromEntries(
            alertPriorities.map((p) => {
              const target = view.items.find((x) => x.priority === p);
              return [p, Object.fromEntries(deadlineSteps.map((s) => [s, String(target?.[field(s)] ?? '')]))];
            }),
          ) as Hours),
    );
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!hours || saved === null || saved === 'failed') return;
    setBusy(true);
    setMessage(null);
    const number = (value: string) => (value.trim() === '' ? null : Number(value));
    const items: ResponseTarget[] = alertPriorities.map((priority) => ({
      priority,
      acknowledgeHours: number(hours[priority].acknowledge),
      assessHours: number(hours[priority].assess),
      closeHours: number(hours[priority].close),
    }));
    client.setResponseTargets(tenant.tenantId, { items, revision: saved.revision }).then(
      (view) => {
        setBusy(false);
        setSaved(view);
        setHours(null);
        setMessage({ role: 'status', text: t('deadlines.saved') });
      },
      (err: unknown) => {
        setBusy(false);
        const conflict = err instanceof ApiError && err.status === 409;
        setMessage({
          role: 'alert',
          text: t(conflict ? 'deadlines.conflict' : err instanceof ApiError && err.status === 400 ? 'deadlines.invalid' : 'rules.failed'),
        });
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="deadlines" aria-busy={saved === null}>
      <h2 id="deadlines">{t('deadlines.title')}</h2>
      <p className="hint">{t('deadlines.lead')}</p>
      {message && (
        <p className="notice" role={message.role}>
          {message.text}
        </p>
      )}
      {saved === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {saved !== null && saved !== 'failed' && !hours && (
        <>
          {saved.items.length === 0 ? (
            <p>{t('deadlines.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('alerts.priority')}</th>
                    {deadlineSteps.map((s) => (
                      <th key={s} scope="col">
                        {t(`deadlines.${s}` as MessageKey)}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {alertPriorities.map((p) => {
                    const target = saved.items.find((x) => x.priority === p);
                    return (
                      <tr key={p}>
                        <td data-label={t('alerts.priority')}>{t(`alerts.priority.${p}` as MessageKey)}</td>
                        {deadlineSteps.map((s) => {
                          const value = target?.[field(s)];
                          return (
                            <td key={s} data-label={t(`deadlines.${s}` as MessageKey)}>
                              {value ? time(value) : t('deadlines.noLimit')}
                            </td>
                          );
                        })}
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
          {canEdit && (
            <div className="actions-row">
              <button type="button" className={saved.items.length === 0 ? 'button-primary' : 'button-secondary'} onClick={() => edit(saved)}>
                {t(saved.items.length === 0 ? 'deadlines.set' : 'deadlines.edit')}
              </button>
            </div>
          )}
        </>
      )}
      {hours && (
        <form className="form" onSubmit={submit}>
          {alertPriorities.map((p) => (
            <fieldset key={p} className="deadlines__form">
              <legend>{t(`alerts.priority.${p}` as MessageKey)}</legend>
              {deadlineSteps.map((s) => (
                <label key={s} className="field">
                  <span>{t(`deadlines.${s}` as MessageKey)}</span>
                  <input
                    type="number"
                    min={1}
                    max={8760}
                    value={hours[p][s]}
                    onChange={(e) => setHours({ ...hours, [p]: { ...hours[p], [s]: e.target.value } })}
                  />
                  <span className="hint">{Number(hours[p][s]) > 0 ? time(Number(hours[p][s])) : t('deadlines.noLimit')}</span>
                </label>
              ))}
            </fieldset>
          ))}
          <p className="hint">{t('deadlines.formHint')}</p>
          <div className="actions-row">
            <button type="submit" className="button-primary" disabled={busy}>
              {t('deadlines.save')}
            </button>
            <button type="button" className="button-quiet" disabled={busy} onClick={() => setHours(null)}>
              {t('members.cancel')}
            </button>
          </div>
        </form>
      )}
    </section>
  );
}
