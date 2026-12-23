// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as intakeApi from '../api/intake';
import type { PublicForm } from '../api/intake';
import { emptyReport, ReportFields, toReportText } from '../components/ReportFields';
import { useI18n } from '../i18n/I18nProvider';
import { Gate } from '../components/Gate';

export type PublicFormClient = Pick<typeof intakeApi, 'getPublicForm' | 'submitPublicReport'>;

const display = (contact: string) => contact.replace(/^(mailto|tel):/, '');

/** A random UUID. randomUUID exists only on https and localhost; a form behind plain http still needs one. */
function submissionId(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = ((b[6] ?? 0) & 0x0f) | 0x40;
  b[8] = ((b[8] ?? 0) & 0x3f) | 0x80;
  const hex = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

function Contacts({ form }: { form: PublicForm }) {
  return (
    <ul className="plain-list">
      {form.contacts.map((c) => (
        <li key={c}>
          <a href={c} rel="noreferrer">
            {display(c)}
          </a>
        </li>
      ))}
    </ul>
  );
}

/** The organisation's public report form (PSCP-099, docs/81 §4), shown without an account. */
export function PublicReportForm({ formKey, client = intakeApi }: { formKey: string; client?: PublicFormClient }) {
  const { t, formatDateTime } = useI18n();
  const [form, setForm] = useState<PublicForm | 'loading' | 'missing' | 'failed'>('loading');
  const [draft, setDraft] = useState(emptyReport);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [receipt, setReceipt] = useState<{ reference: string; receivedAt: string } | null>(null);
  // One id per report: pressing "send" again after a lost answer does not make a second report.
  const submission = useRef<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getPublicForm(formKey, controller.signal).then(setForm, (err: unknown) => {
      if (!controller.signal.aborted) setForm(err instanceof ApiError && err.status === 404 ? 'missing' : 'failed');
    });
    return () => controller.abort();
  }, [client, formKey]);

  if (form === 'loading')
    return (
      <p className="boot" role="status">
        {t('session.loading')}
      </p>
    );
  if (form === 'missing' || form === 'failed')
    return (
      <Gate title={t('intake.public.title')}>
        <p className="notice" role="alert">
          {t(form === 'missing' ? 'intake.public.missing' : 'intake.public.failed')}
        </p>
      </Gate>
    );

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    submission.current ??= submissionId();
    client.submitPublicReport(formKey, { ...toReportText(draft), submissionId: submission.current }).then(
      (r) => {
        setReceipt(r);
        setDraft(emptyReport);
      },
      (err: unknown) => {
        setBusy(false);
        const status = err instanceof ApiError ? err.status : 0;
        setError(
          t(
            status === 429
              ? 'intake.public.tooMany'
              : status === 400 || status === 413
                ? 'intake.public.invalid'
                : status === 404
                  ? 'intake.public.missing'
                  : 'intake.public.notSent',
          ),
        );
      },
    );
  };

  if (receipt)
    return (
      <Gate title={t('intake.public.sent')} wide>
        <p className="lead" role="status">
          {t('intake.public.sentLead').replace('{organisation}', form.organisation)}
        </p>
        <dl className="facts">
          <div>
            <dt>{t('intake.reference')}</dt>
            <dd className="mono">{receipt.reference}</dd>
          </div>
          <div>
            <dt>{t('intake.receivedAt')}</dt>
            <dd>{formatDateTime(new Date(receipt.receivedAt))}</dd>
          </div>
        </dl>
        <p>{t('intake.public.sentNext')}</p>
        <Contacts form={form} />
      </Gate>
    );

  return (
    <Gate title={t('intake.public.heading').replace('{organisation}', form.organisation)} wide>
      <p className="lead">{t('intake.public.lead').replace('{acknowledge}', String(form.acknowledgeDays)).replace('{decide}', String(form.decisionDays))}</p>
      <div className="gate__contacts">
        <p className="hint">{t('intake.public.otherWays')}</p>
        <Contacts form={form} />
        {form.policyUrl && (
          <p>
            <a href={form.policyUrl} rel="noreferrer">
              {t('intake.public.policy')}
            </a>
          </p>
        )}
      </div>
      <form className="form gate__form" onSubmit={submit}>
        <ReportFields value={draft} onChange={setDraft} />
        <p className="hint">{t('intake.public.privacy').replace('{organisation}', form.organisation)}</p>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button-primary" disabled={busy}>
          {t(busy ? 'intake.public.sending' : 'intake.public.send')}
        </button>
      </form>
    </Gate>
  );
}
