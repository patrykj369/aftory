// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// IdP group mapping (PSCP-080, docs/17 §2b): which groups from the identity provider give which roles here. The server
// applies a saved mapping at once and at every sign-in; this panel only edits the rule list.
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import { roles as allRoles, type IdpRoleMapping, type IdpRoleRule, type Membership, type Role, type SavedIdpRoleMapping } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';
import { ProductLimitField, useLimitText, type ProductChoice } from '../components/ProductAccess';

export type IdpMappingApi = Pick<typeof identityApi, 'getIdpMapping' | 'saveIdpMapping'>;

type Load = { kind: 'loading' } | { kind: 'ready'; value: IdpRoleMapping } | { kind: 'failed' };

const roleKey = (r: Role) => `role.${r}` as MessageKey;

interface Row extends IdpRoleRule {
  key: number;
}

let nextKey = 1;
const toRows = (rules: IdpRoleRule[]): Row[] => rules.map((r) => ({ ...r, key: nextKey++ }));

export function IdpMapping({
  tenant,
  client,
  products,
  onSaved,
}: {
  tenant: Membership;
  client: IdpMappingApi;
  products: ProductChoice[] | 'failed' | null;
  onSaved: () => void;
}) {
  const limitText = useLimitText(products);
  const { t, formatDateTime } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [state, setState] = useState<Load>({ kind: 'loading' });
  const [rows, setRows] = useState<Row[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<SavedIdpRoleMapping | null>(null);
  const [busy, setBusy] = useState(false);
  const [version, setVersion] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    client.getIdpMapping(tenant.tenantId, controller.signal).then(
      (value) => {
        setState({ kind: 'ready', value });
        setRows(toRows(value.rules));
      },
      () => {
        if (!controller.signal.aborted) setState({ kind: 'failed' });
      },
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  if (state.kind === 'loading') {
    return (
      <section className="panel" aria-labelledby="idp-title" aria-busy="true">
        <h2 id="idp-title">{t('idp.title')}</h2>
        <p className="hint">{t('idp.loading')}</p>
      </section>
    );
  }

  if (state.kind === 'failed') {
    return (
      <section className="panel" aria-labelledby="idp-title">
        <h2 id="idp-title">{t('idp.title')}</h2>
        <p className="notice" role="alert">
          {t('idp.failed')}
        </p>
      </section>
    );
  }

  const mapping = state.value;
  const domain = mapping.source === 'domain';
  const update = (key: number, change: Partial<IdpRoleRule>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...change } : r)));
  const toggle = (row: Row, role: Role) => update(row.key, { roles: row.roles.includes(role) ? row.roles.filter((x) => x !== role) : [...row.roles, role] });

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSaved(null);
    const rules = rows.map(({ group, roles, productIds }) => ({
      group: group.trim(),
      roles,
      productIds: roles.includes('administrator') ? null : (productIds ?? null),
    }));
    if (rules.some((r) => r.group === '' || r.roles.length === 0 || r.productIds?.length === 0)) {
      setError(t('idp.incomplete'));
      return;
    }
    setBusy(true);
    try {
      const result = await client.saveIdpMapping(tenant.tenantId, mapping.revision, rules);
      setSaved(result);
      setState({ kind: 'ready', value: result.mapping });
      setRows(toRows(result.mapping.rules));
      onSaved();
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) setError(t('idp.lastAdmin'));
      else if (err instanceof ApiError && err.status === 412) {
        setError(t('idp.stale'));
        setVersion((v) => v + 1);
      } else if (err instanceof ApiError && err.status === 400) setError(t('idp.invalid'));
      else setError(t('members.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="idp-title">
      <div>
        <h2 id="idp-title">{t(domain ? 'idp.titleDomain' : 'idp.title')}</h2>
        <p className="hint">{t(domain ? 'idp.leadDomain' : 'idp.lead')}</p>
      </div>
      <p>
        {mapping.revision === 0 || mapping.rules.length === 0 ? (
          <span className="status status-unknown">{t('idp.off')}</span>
        ) : (
          <span className="status status-ok">{t('idp.on')}</span>
        )}
        {mapping.revision > 0 && mapping.updatedAt && (
          <span className="hint">
            {' '}
            · {t('idp.revision')} {mapping.revision} · {mapping.updatedByName ?? '—'},{' '}
            <time dateTime={mapping.updatedAt}>{formatDateTime(new Date(mapping.updatedAt))}</time>
          </span>
        )}
      </p>
      {mapping.source === 'none' && <p className="hint">{t('idp.none')}</p>}
      {!domain && mapping.source !== 'none' && (
        <dl className="facts">
          <div>
            <dt>{t('idp.claim')}</dt>
            <dd className="mono">{mapping.groupsClaim}</dd>
          </div>
          {mapping.issuer && (
            <div>
              <dt>{t('idp.issuer')}</dt>
              <dd className="mono idp-issuer">{mapping.issuer}</dd>
            </div>
          )}
        </dl>
      )}

      {!isAdmin && rows.length > 0 && (
        <ul className="plain-list">
          {rows.map((r) => (
            <li key={r.key}>
              <span className="mono">{r.group}</span> · {r.roles.map((x) => t(roleKey(x))).join(', ')}
              {r.productIds && ` · ${t('access.only')} ${limitText(r.productIds)}`}
            </li>
          ))}
        </ul>
      )}

      {isAdmin && mapping.source !== 'none' && (
        <form className="form" onSubmit={(e) => void submit(e)}>
          {rows.length === 0 && <p className="hint">{t('idp.noRules')}</p>}
          {rows.map((r, i) => (
            <fieldset key={r.key} className="roles idp-rule">
              <legend className="visually-hidden">
                {t('idp.rule')} {i + 1}
              </legend>
              <label className="field">
                <span>{t(domain ? 'idp.groupDomain' : 'idp.group')}</span>
                <input type="text" className="mono" maxLength={256} value={r.group} onChange={(e) => update(r.key, { group: e.target.value })} />
              </label>
              {allRoles.map((role) => (
                <label key={role} className="check">
                  <input type="checkbox" checked={r.roles.includes(role)} onChange={() => toggle(r, role)} />
                  {t(roleKey(role))}
                </label>
              ))}
              <button type="button" className="button-quiet" onClick={() => setRows((rs) => rs.filter((x) => x.key !== r.key))}>
                {t('idp.remove')}
              </button>
              <ProductLimitField
                value={r.productIds ?? null}
                products={products}
                administrator={r.roles.includes('administrator')}
                onChange={(productIds) => update(r.key, { productIds })}
              />
            </fieldset>
          ))}
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          {saved && (
            <p className="hint" role="status">
              {t('idp.saved')
                .replace('{granted}', String(saved.granted))
                .replace('{changed}', String(saved.changed))
                .replace('{revoked}', String(saved.revoked))}
            </p>
          )}
          <div className="actions-row">
            <button
              type="button"
              className="button-secondary"
              disabled={rows.length >= 100}
              onClick={() => setRows((rs) => [...rs, ...toRows([{ group: '', roles: ['viewer'] }])])}
            >
              {t('idp.add')}
            </button>
            <button type="submit" className="button-primary" disabled={busy}>
              {t('idp.save')}
            </button>
          </div>
          <p className="hint">{t('idp.howItApplies')}</p>
        </form>
      )}
    </section>
  );
}
