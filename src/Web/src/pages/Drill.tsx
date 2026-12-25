// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type CSSProperties, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as plannerApi from '../api/planner';
import type { Drill as Result, DrillComponent, DrillQuestion, DrillVerdict } from '../api/planner';
import { PlanBoard } from '../components/PlanBoard';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useFilters } from '../router';

export type DrillClient = Pick<typeof plannerApi, 'listDrillComponents' | 'runDrill'>;

/** Everything that is neither affected nor safe waits for data; it is counted together and named one by one below. */
const safe = new Set(['not_affected', 'fixed']);
const tone = (state: string) => (state === 'affected' ? 'hit' : safe.has(state) ? 'safe' : 'open');
const verdictTag: Record<DrillVerdict, string> = {
  hit: 'tag tag--affected',
  undecided: 'tag tag--review',
  no_sbom: 'tag tag--unknown',
  clear: 'tag tag--verified',
};

/**
 * A drill (PSCP-145, docs/100): a person supposes a vulnerability in a component they ship and sees at once which
 * installations it would touch, what nobody knows, and how long finding out would take. Nothing is stored.
 */
export function Drill({ tenant, client = plannerApi }: { tenant: Membership; client?: DrillClient }) {
  const { t } = useI18n();
  const [asked, ask] = useFilters(['ecosystem', 'name', 'introduced', 'fixedIn', 'minutes']);
  const { ecosystem, name, introduced, fixedIn } = asked;
  const [result, setResult] = useState<{ for: string; value: Result | 'failed' | string[] } | null>(null);
  const key = ecosystem && name ? [ecosystem, name, introduced ?? '', fixedIn ?? ''].join('|') : null;

  useEffect(() => {
    if (!ecosystem || !name || !key) return;
    const controller = new AbortController();
    client.runDrill(tenant.tenantId, { ecosystem, name, introduced, fixedIn }, controller.signal).then(
      (value) => setResult({ for: key, value }),
      (e: unknown) => {
        if (!controller.signal.aborted) setResult({ for: key, value: e instanceof ApiError && e.errors ? Object.keys(e.errors) : 'failed' });
      },
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, ecosystem, name, introduced, fixedIn, key]);

  const now = result && result.for === key ? result.value : null;
  return (
    <>
      <header className="page-header">
        <h1>{t('nav.drill')}</h1>
        <p className="lead">{t('drill.lead')}</p>
      </header>
      <Question
        key={`question|${key ?? ''}`}
        tenant={tenant}
        client={client}
        asked={ecosystem && name ? { ecosystem, name, introduced, fixedIn } : null}
        wrong={Array.isArray(now) ? now : []}
        onAsk={(q) => ask({ ...q, introduced: q.introduced ?? '', fixedIn: q.fixedIn ?? '', minutes: '' })}
      />
      {key && now === null && (
        <p className="hint" role="status">
          {t('drill.running')}
        </p>
      )}
      {now === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {now !== null && now !== 'failed' && !Array.isArray(now) && (
        <Outcome key={key} result={now} name={name ?? ''} minutes={Number(asked.minutes) || 0} onMinutes={(n) => ask({ minutes: String(n) })} />
      )}
    </>
  );
}

function Question({
  tenant,
  client,
  asked,
  wrong,
  onAsk,
}: {
  tenant: Membership;
  client: DrillClient;
  asked: DrillQuestion | null;
  wrong: string[];
  onAsk: (q: DrillQuestion) => void;
}) {
  const { t } = useI18n();
  const [search, setSearch] = useState('');
  const [items, setItems] = useState<DrillComponent[] | 'failed' | null>(null);
  const [picked, setPicked] = useState<{ ecosystem: string; name: string } | null>(asked);
  const [introduced, setIntroduced] = useState(asked?.introduced ?? '');
  const [fixedIn, setFixedIn] = useState(asked?.fixedIn ?? '');

  useEffect(() => {
    const controller = new AbortController();
    const timer = setTimeout(
      () =>
        client.listDrillComponents(tenant.tenantId, search.trim(), controller.signal).then(
          (page) => setItems(page.items),
          () => !controller.signal.aborted && setItems('failed'),
        ),
      search ? 250 : 0,
    );
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [client, tenant.tenantId, search]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (picked) onAsk({ ecosystem: picked.ecosystem, name: picked.name, introduced: introduced.trim() || undefined, fixedIn: fixedIn.trim() || undefined });
  };
  const list = Array.isArray(items) ? items : [];
  const chosen = list.find((c) => c.ecosystem === picked?.ecosystem && c.name === picked.name);
  const versions = chosen?.versions ?? [];
  const ranges = chosen?.ranges ?? true;
  const wrongText = (field: string) => (wrong.includes(field) ? t('drill.versionInvalid') : null);

  return (
    <section className="panel" aria-labelledby="drill-question">
      <h2 id="drill-question">{t('drill.question')}</h2>
      <form className="drill-form" onSubmit={submit}>
        <label className="field">
          <span>{t('drill.search')}</span>
          <input type="search" value={search} placeholder={t('drill.searchHint')} onChange={(e) => setSearch(e.target.value)} />
        </label>
        {items === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {items !== null && items !== 'failed' && items.length === 0 && <p className="hint">{t(search ? 'drill.noComponent' : 'drill.noSbom')}</p>}
        <ul className="drill-components" aria-label={t('drill.components')}>
          {list.slice(0, 12).map((c) => (
            <li key={`${c.ecosystem}:${c.name}`}>
              <button
                type="button"
                aria-pressed={picked?.ecosystem === c.ecosystem && picked.name === c.name}
                onClick={() => {
                  setPicked({ ecosystem: c.ecosystem, name: c.name });
                  setIntroduced('');
                  setFixedIn('');
                }}
              >
                <span>{c.name}</span>
                <span className="hint">
                  {c.ecosystem} · {t('drill.inReleases').replace('{n}', String(c.releases))}
                </span>
              </button>
            </li>
          ))}
        </ul>
        {picked && (
          <div className="form-inline">
            {ranges ? (
              <>
                <label className="field field--narrow">
                  <span>{t('drill.from')}</span>
                  <input value={introduced} list="drill-versions" placeholder={t('drill.fromAny')} onChange={(e) => setIntroduced(e.target.value)} />
                  {wrongText('introduced') && <span className="drill-form__error">{wrongText('introduced')}</span>}
                </label>
                <label className="field field--narrow">
                  <span>{t('drill.to')}</span>
                  <input value={fixedIn} list="drill-versions" placeholder={t('drill.toAny')} onChange={(e) => setFixedIn(e.target.value)} />
                  {wrongText('fixedIn') && <span className="drill-form__error">{wrongText('fixedIn')}</span>}
                </label>
                <datalist id="drill-versions">
                  {versions.map((v) => (
                    <option key={v} value={v} />
                  ))}
                </datalist>
              </>
            ) : (
              <p className="hint">{t('drill.noRanges').replace('{ecosystem}', picked.ecosystem)}</p>
            )}
            <button type="submit" className="button-primary">
              {t('drill.run').replace('{name}', picked.name)}
            </button>
          </div>
        )}
      </form>
    </section>
  );
}

function Outcome({ result, name, minutes, onMinutes }: { result: Result; name: string; minutes: number; onMinutes: (n: number) => void }) {
  const { t } = useI18n();
  const count = (kind: string) => result.installations.filter((i) => tone(i.state) === kind).length;
  const hit = count('hit');
  const open = count('open');
  return (
    <>
      <section className="panel drill" aria-labelledby="drill-result">
        <div className="drill__head">
          <h2 id="drill-result">
            {hit > 0
              ? t('drill.verdict').replace('{name}', name).replace('{n}', String(hit)).replace('{customers}', String(result.affectedCustomers))
              : t(open > 0 ? 'drill.verdictUnknown' : 'drill.verdictNone').replace('{name}', name)}
          </h2>
          <p className="drill__note">{t('drill.supposed')}</p>
        </div>
        <dl className="drill__sums">
          <div className={hit > 0 ? 'is-hit' : undefined}>
            <dt>{t('drill.affected')}</dt>
            <dd>{hit}</dd>
          </div>
          <div className={open > 0 ? 'is-open' : undefined}>
            <dt>{t('drill.open')}</dt>
            <dd>{open}</dd>
          </div>
          <div className="is-safe">
            <dt>{t('drill.safe')}</dt>
            <dd>{count('safe')}</dd>
          </div>
          <div>
            <dt>{t('drill.answer')}</dt>
            <dd>{result.elapsedMs < 1000 ? `${result.elapsedMs} ms` : `${(result.elapsedMs / 1000).toFixed(1)} s`}</dd>
          </div>
        </dl>
        {result.installations.length > 0 && (
          <ul className="drill__map" aria-label={t('drill.map')}>
            {result.installations.map((i, n) => (
              <li key={i.id} className={`is-${tone(i.state)}`} style={{ '--i': Math.min(n, 60) } as CSSProperties}>
                <Link href={`/installations/${i.id}`}>
                  <span className="drill__customer">{i.customerName}</span>
                  <span className="drill__site">{i.externalId}</span>
                  <span className="drill__state">{t(`exposure.state.${i.state}` as MessageKey)}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
        {result.truncated && <p className="hint">{t('drill.truncated')}</p>}
        <p className="hint">{t('drill.assumption')}</p>
      </section>

      {result.gaps.length > 0 && (
        <>
          <div className="page-header">
            <h2>{t('drill.plan')}</h2>
            <p className="hint">{t('drill.planLead')}</p>
          </div>
          <PlanBoard view={result} minutes={minutes} onMinutes={onMinutes} footer={() => <p className="hint gapplan__next">{t('drill.noTasks')}</p>} />
        </>
      )}

      <section className="panel" aria-labelledby="drill-releases">
        <h2 id="drill-releases">{t('drill.releases')}</h2>
        {result.releases.length === 0 && <p className="hint">{t('drill.noReleases')}</p>}
        {result.releases.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('drill.release')}</th>
                  <th scope="col">{t('drill.componentVersion')}</th>
                  <th scope="col">{t('drill.wouldBe')}</th>
                  <th scope="col">{t('drill.runs')}</th>
                </tr>
              </thead>
              <tbody>
                {result.releases.map((r) => (
                  <tr key={r.id}>
                    <td data-label={t('drill.release')}>
                      <Link href={`/releases/${r.id}`}>
                        {r.productName} {r.versionLabel}
                      </Link>
                    </td>
                    <td data-label={t('drill.componentVersion')}>{r.componentVersions.join(', ') || '—'}</td>
                    <td data-label={t('drill.wouldBe')}>
                      <span className={verdictTag[r.verdict]}>{t(`drill.verdict.${r.verdict}`)}</span>
                    </td>
                    <td data-label={t('drill.runs')}>{r.installations}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}
