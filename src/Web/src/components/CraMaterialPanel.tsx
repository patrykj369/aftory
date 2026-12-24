// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as reportingApi from '../api/reporting';
import { craStages, type CraMaterial, type CraMaterialField, type CraReportStage } from '../api/reporting';
import { useI18n } from '../i18n/I18nProvider';
import { hasAnyRole } from '../session/SessionProvider';
import { AiAssist, AnswerList, type AiAssistClient } from './AiAssist';
import { CopyText } from './CopyText';
import { RecordLink, coded } from './DataRows';
import { LinkedIdentifiers } from './LinkedIdentifiers';

export type CraMaterialClient = Pick<typeof reportingApi, 'getCraMaterial'>;

const stateTag = { recorded: 'tag tag--flush tag--verified', missing: 'tag tag--flush tag--review', by_person: 'tag tag--flush tag--unknown' } as const;

/** Fields whose values are codes, with the words for them. */
const codedFields: Partial<Record<string, string>> = { severity: 'severity.', malicious_suspected: 'cra.malicious.', incident_criterion: 'cra.criterion.' };

/**
 * What Aftory holds for one report of a CRA case, field by field, and what is missing (FR-099, docs/76 §5). It does not
 * say whether the report is due and sends nothing. A local model can help with the wording; a person checks, completes
 * and submits the report outside Aftory.
 */
export function CraMaterialPanel({
  tenant,
  caseId,
  version,
  client = reportingApi,
  aiClient,
  aiPollMs,
}: {
  tenant: Membership;
  caseId: string;
  /** Changes with the case's trail, so the fields are read again. */
  version?: number;
  client?: CraMaterialClient;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
}) {
  const { t, locale, formatDateTime } = useI18n();
  const [stage, setStage] = useState<CraReportStage>('early_warning');
  const [loaded, setLoaded] = useState<{ stage: CraReportStage; material: CraMaterial | null } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getCraMaterial(tenant.tenantId, caseId, stage, controller.signal).then(
      (material) => setLoaded({ stage, material }),
      () => !controller.signal.aborted && setLoaded({ stage, material: null }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, caseId, stage, version]);

  const current = loaded?.stage === stage ? loaded : null;
  const material = current?.material ?? null;
  const values = (f: CraMaterialField) => {
    const words = codedFields[f.key];
    return f.values.map((v) => (/^\d{4}-\d\d-\d\dT/.test(v) ? formatDateTime(new Date(v)) : words ? coded(t, v, words) : v));
  };
  const open = (f: CraMaterialField) => (f.toCheck?.length ? ` [${t('cra.material.toCheckPlain').replace('{items}', f.toCheck.join(', '))}]` : '');
  const plain =
    material?.fields
      .map((f) => `${coded(t, f.key, 'cra.field.')}: ${f.state === 'recorded' ? values(f).join(', ') : `[${t('cra.material.fill')}]`}${open(f)}`)
      .join('\n') ?? '';
  // From the record, not from the model: a draft that leaves a gap out still shows it.
  const gaps =
    material?.fields
      .filter((f) => f.state !== 'recorded' || f.toCheck?.length)
      .map((f) => ({ name: coded(t, f.key, 'cra.field.'), mark: f.state === 'recorded' ? open(f) : ` [${t('cra.material.fill')}]${open(f)}` })) ?? [];
  return (
    <>
      <section className="panel" aria-labelledby="cra-material" aria-busy={current === null}>
        <div className="panel-head">
          <div>
            <h2 id="cra-material">{t('cra.material')}</h2>
            <p className="hint">{t('cra.material.lead')}</p>
          </div>
          {material && <CopyText text={plain} label={t('cra.material.copy')} />}
        </div>
        <div className="segmented" role="group" aria-label={t('cra.stage')}>
          {craStages.map((s) => (
            <button key={s} type="button" className="segmented__option" aria-pressed={stage === s} onClick={() => setStage(s)}>
              {t(`cra.material.stage.${s}`)}
            </button>
          ))}
        </div>
        {current && !material && <p className="hint">{t('product.failed')}</p>}
        {material && (
          <>
            <LinkedIdentifiers linked={material.linked ?? undefined} />
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('cra.material.field')}</th>
                    <th scope="col">{t('cra.material.state')}</th>
                    <th scope="col">{t('cra.material.value')}</th>
                  </tr>
                </thead>
                <tbody>
                  {material.fields.map((f) => (
                    <tr key={f.key}>
                      <td data-label={t('cra.material.field')}>{coded(t, f.key, 'cra.field.')}</td>
                      <td data-label={t('cra.material.state')}>
                        <span className={stateTag[f.state]}>{t(`cra.material.state.${f.state}`)}</span>
                      </td>
                      <td data-label={t('cra.material.value')}>
                        {f.values.length === 0 ? (
                          '—'
                        ) : f.record && f.record.kind !== 'advisory' && f.values[0] === f.record.name ? (
                          <RecordLink record={f.record} />
                        ) : (
                          values(f).join(', ')
                        )}
                        {!!f.toCheck?.length && (
                          <span className="hint observation__sub">
                            {t(f.key === 'corrective_measure' ? 'cra.material.fixToCheck' : 'cra.material.toCheck').replace('{items}', f.toCheck.join(', '))}
                          </span>
                        )}
                        {f.record?.kind === 'advisory' && (
                          <span className="hint observation__sub">{t('cra.material.from').replace('{source}', f.record.name)}</span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="hint">{t('cra.material.guide').replace('{guide}', material.guide)}</p>
          </>
        )}
      </section>
      {material && hasAnyRole(tenant, 'administrator', 'security-manager') && (
        <AiAssist
          key={stage}
          tenant={tenant}
          feature="cra_draft"
          refs={{ caseId, stage }}
          language={locale}
          title={t('cra.ai')}
          lead={t('cra.ai.lead')}
          runLabel={t('cra.ai.run')}
          client={aiClient}
          pollMs={aiPollMs}
        >
          {(detail) => {
            const text = typeof detail.result?.text === 'string' ? detail.result.text : '';
            return (
              <>
                <p className="draft-text">{text}</p>
                <AnswerList title={t('cra.ai.gaps')} items={gaps.map((g) => g.name)} />
                <AnswerList title={t('cra.ai.notes')} items={detail.result?.notes} />
                <CopyText text={[text, ...gaps.map((g) => `${g.name}:${g.mark}`)].join('\n')} label={t('summary.ai.copy')} />
              </>
            );
          }}
        </AiAssist>
      )}
    </>
  );
}
