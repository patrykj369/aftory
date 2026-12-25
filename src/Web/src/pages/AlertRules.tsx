// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import * as alertApi from '../api/alerts';
import type { AlertChannel, AlertingStatus, AlertPriority, AlertRule, AlertRuleInput } from '../api/alerts';
import { alertChannels, alertPriorities, teamReaches, type AlertAudience, type EscalationStep, type TeamReach } from '../api/alerts';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import type { Member, Membership, Role } from '../api/identity';
import * as productApi from '../api/products';
import * as teamsApi from '../api/teams';
import { duration } from '../components/PlanBoard';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';

export type AlertRulesClient = Pick<typeof alertApi, 'listRules' | 'createRule' | 'updateRule' | 'removeRule' | 'getAlertingStatus'> &
  Pick<typeof identityApi, 'listMembers'> &
  Pick<typeof productApi, 'listProducts'> &
  Pick<typeof teamsApi, 'listTeams'>;

const defaultClient: AlertRulesClient = {
  ...alertApi,
  listMembers: identityApi.listMembers,
  listProducts: productApi.listProducts,
  listTeams: teamsApi.listTeams,
};

const roleNames: Role[] = ['administrator', 'security-manager', 'operator', 'viewer'];

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

interface Context {
  rules: AlertRule[];
  maxRules: number;
  status: AlertingStatus;
  members: Member[];
  products: { id: string; name: string }[];
  teams: { id: string; name: string }[];
}

const maxSteps = 5;

/**
 * A new rule tells whoever is on call in the team that owns the product, once there are teams, else the security managers. It
 * starts with e-mail only where the operator has set up a mail server.
 */
const blank = (status: AlertingStatus, teams: boolean): AlertRuleInput => ({
  name: '',
  enabled: true,
  productIds: [],
  minPriority: 'immediate',
  roles: teams ? [] : ['security-manager'],
  userIds: [],
  teamIds: [],
  responsibleTeam: teams,
  reach: 'on_call',
  channels: status.channels.some((c) => c.channel === 'email' && c.available) ? ['in_app', 'email'] : ['in_app'],
  fallback: 'in_app',
  escalation: [],
  quietFrom: '',
  quietTo: '',
  timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC',
});

const toInput = (r: AlertRule): AlertRuleInput => ({
  name: r.name,
  enabled: r.enabled,
  productIds: r.productIds,
  minPriority: r.minPriority,
  roles: r.roles,
  userIds: r.userIds,
  channels: r.channels,
  fallback: r.fallback ?? '',
  teamIds: r.teamIds,
  responsibleTeam: r.responsibleTeam,
  reach: r.reach,
  escalation: r.escalation,
  quietFrom: r.quietFrom ?? '',
  quietTo: r.quietTo ?? '',
  timeZone: r.timeZone,
  revision: r.revision,
});

/**
 * Who hears about which security alert, on which channel (PSCP-091, FR-083/084, docs/69 §3). The administrator edits;
 * the Security Manager reads. The channels' availability comes from the installation's operator. `changed` grows when a
 * webhook was added or removed next to this list, so the state of that channel is read again.
 */
export function AlertRules({ tenant, client = defaultClient, changed = 0 }: { tenant: Membership; client?: AlertRulesClient; changed?: number }) {
  const { t } = useI18n();
  const canEdit = hasAnyRole(tenant, 'administrator');
  const [load, setLoad] = useState<Load<Context>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [editing, setEditing] = useState<{ id: string | null; input: AlertRuleInput } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    const s = controller.signal;
    Promise.all([
      client.listRules(tenant.tenantId, s),
      client.getAlertingStatus(tenant.tenantId, s),
      client.listMembers(tenant.tenantId, s),
      client.listProducts(tenant.tenantId, false, null, s),
      client.listTeams(tenant.tenantId, s),
    ]).then(
      ([rules, status, members, products, teams]) =>
        setLoad({
          kind: 'ready',
          value: {
            rules: rules.items,
            maxRules: rules.maxRules,
            status,
            members: members.filter((m) => m.status === 'active'),
            products: products.items.map((p) => ({ id: p.id, name: p.name })),
            teams: teams.items.map((x) => ({ id: x.id, name: x.name })),
          },
        }),
      () => !s.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version, changed]);

  const done = (message: string) => {
    setBusy(false);
    setEditing(null);
    setSaved(message);
    setVersion((v) => v + 1);
  };

  const failed = (err: unknown) => {
    setBusy(false);
    const field = err instanceof ApiError && err.errors ? Object.entries(err.errors).map(([k, v]) => `${k}: ${v.join(' ')}`) : [];
    setError(
      err instanceof ApiError && err.status === 409 ? t('rules.conflict') : field.length > 0 ? `${t('rules.invalid')} ${field.join(' ')}` : t('rules.failed'),
    );
  };

  const save = (e: FormEvent) => {
    e.preventDefault();
    if (!editing) return;
    setBusy(true);
    setError(null);
    const call = editing.id ? client.updateRule(tenant.tenantId, editing.id, editing.input) : client.createRule(tenant.tenantId, editing.input);
    call.then((r) => done(t('rules.saved').replace('{name}', r.name)), failed);
  };

  const toggle = (rule: AlertRule) => {
    setBusy(true);
    setError(null);
    client
      .updateRule(tenant.tenantId, rule.id, { enabled: !rule.enabled, revision: rule.revision })
      .then((r) => done(t(r.enabled ? 'rules.enabledNow' : 'rules.disabledNow').replace('{name}', r.name)), failed);
  };

  const remove = (rule: AlertRule) => {
    setBusy(true);
    setError(null);
    client.removeRule(tenant.tenantId, rule.id).then(() => done(t('rules.removed').replace('{name}', rule.name)), failed);
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('rules.title')}</h1>
        <p className="lead">{t('rules.lead')}</p>
      </header>
      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {load.kind === 'ready' && (
        <>
          <section className="panel" aria-labelledby="rules-list">
            <h2 id="rules-list">{t('rules.list')}</h2>
            {saved && (
              <p className="notice" role="status">
                {saved}
              </p>
            )}
            {load.value.rules.length === 0 ? (
              <p className="hint">{t('rules.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="table table--stack">
                  <thead>
                    <tr>
                      <th scope="col">{t('rules.name')}</th>
                      <th scope="col">{t('rules.covers')}</th>
                      <th scope="col">{t('rules.who')}</th>
                      <th scope="col">{t('rules.channelsCol')}</th>
                      <th scope="col">
                        <span className="visually-hidden">{t('monitoring.actions')}</span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {load.value.rules.map((r) => (
                      <tr key={r.id}>
                        <td data-label={t('rules.name')}>
                          {r.name}{' '}
                          <span className={`tag tag--flush ${r.enabled ? 'tag--verified' : 'tag--unknown'}`}>{t(r.enabled ? 'rules.on' : 'rules.off')}</span>
                        </td>
                        <td data-label={t('rules.covers')}>
                          {t(`rules.min.${r.minPriority}` as MessageKey)}
                          <span className="hint block">
                            {r.productIds.length === 0
                              ? t('rules.allProducts')
                              : r.productIds.map((id) => load.value.products.find((p) => p.id === id)?.name ?? '—').join(', ')}
                          </span>
                        </td>
                        <td data-label={t('rules.who')}>
                          {audience(r, load.value, t) || '—'}
                          {r.escalation.map((step) => (
                            <span key={step.afterMinutes} className="hint block">
                              {t('rules.escalatesAfter')
                                .replace('{time}', duration(step.afterMinutes))
                                .replace('{who}', audience(step, load.value, t))}
                            </span>
                          ))}
                        </td>
                        <td data-label={t('rules.channelsCol')}>
                          {r.channels.map((c) => t(`alerts.channel.${c}` as MessageKey)).join(', ')}
                          {r.fallback && (
                            <span className="hint block">{t('rules.fallbackIs').replace('{c}', t(`alerts.channel.${r.fallback}` as MessageKey))}</span>
                          )}
                          {r.quietFrom && r.quietTo && (
                            <span className="hint block">
                              {t('rules.quietIs').replace('{from}', r.quietFrom).replace('{to}', r.quietTo).replace('{tz}', r.timeZone)}
                            </span>
                          )}
                        </td>
                        <td className="cell-actions">
                          {canEdit && (
                            <>
                              <button type="button" className="button-quiet" disabled={busy} onClick={() => setEditing({ id: r.id, input: toInput(r) })}>
                                {t('rules.edit')}
                              </button>
                              <button type="button" className="button-quiet" disabled={busy} onClick={() => toggle(r)}>
                                {t(r.enabled ? 'rules.disable' : 'rules.enable')}
                              </button>
                              <button type="button" className="button-quiet" disabled={busy} onClick={() => remove(r)}>
                                {t('rules.remove')}
                              </button>
                            </>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {canEdit && !editing && load.value.rules.length < load.value.maxRules && (
              <p>
                <button
                  type="button"
                  className="button-primary"
                  onClick={() => setEditing({ id: null, input: blank(load.value.status, load.value.teams.length > 0) })}
                >
                  {t('rules.add')}
                </button>
              </p>
            )}
            {error && !editing && (
              <p className="notice" role="alert">
                {error}
              </p>
            )}
            <details className="details">
              <summary>{t('rules.priorities')}</summary>
              <p className="hint">{t('rules.policy')}</p>
            </details>
          </section>

          {editing && (
            <RuleForm
              context={load.value}
              input={editing.input}
              isNew={editing.id === null}
              busy={busy}
              error={error}
              onChange={(input) => setEditing({ ...editing, input })}
              onSubmit={save}
              onCancel={() => {
                setEditing(null);
                setError(null);
              }}
            />
          )}

          <section className="panel" aria-labelledby="rules-channels">
            <h2 id="rules-channels">{t('rules.channels')}</h2>
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('alerts.channel')}</th>
                    <th scope="col">{t('rules.availability')}</th>
                    <th scope="col">{t('rules.lastWeek')}</th>
                  </tr>
                </thead>
                <tbody>
                  {load.value.status.channels.map((c) => (
                    <tr key={c.channel}>
                      <td data-label={t('alerts.channel')}>{t(`alerts.channel.${c.channel}` as MessageKey)}</td>
                      <td data-label={t('rules.availability')}>
                        <span className={`tag tag--flush ${c.available ? 'tag--verified' : 'tag--unknown'}`}>
                          {t(c.available ? 'rules.available' : 'rules.notSetUp')}
                        </span>
                        {!c.available && <span className="hint block">{t(`rules.setUp.${c.channel}` as MessageKey)}</span>}
                      </td>
                      <td data-label={t('rules.lastWeek')}>
                        {[
                          `${t('alerts.delivery.sent')}: ${c.sent}`,
                          ...(c.failed > 0 ? [`${t('alerts.delivery.failed')}: ${c.failed}`] : []),
                          ...(c.unavailable > 0 ? [`${t('alerts.delivery.unavailable')}: ${c.unavailable}`] : []),
                          ...(c.waiting > 0 ? [`${t('rules.waiting')}: ${c.waiting}`] : []),
                        ].join(' · ')}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        </>
      )}
    </>
  );
}

function memberName(members: Member[], id: string) {
  const m = members.find((x) => x.userId === id);
  return m?.displayName ?? m?.email ?? '—';
}

/** Whom a rule or a step tells, in words. */
function audience(to: AlertAudience, context: Context, t: (key: MessageKey) => string) {
  const teams = [...(to.responsibleTeam ? [t('rules.responsibleTeam')] : []), ...to.teamIds.map((id) => context.teams.find((x) => x.id === id)?.name ?? '—')];
  return [
    ...teams.map((name) => `${name} (${t(`rules.reach.${to.reach}`)})`),
    ...to.roles.map((x) => t(`role.${x}` as MessageKey)),
    ...to.userIds.map((id) => memberName(context.members, id)),
  ].join(', ');
}

/** The first step goes to the leader of the team, the next ones to the administrators, each twice as late as the one before. */
const nextStep = (steps: EscalationStep[], context: Context): EscalationStep => {
  const team = steps.length === 0 && context.teams.length > 0;
  return {
    afterMinutes: Math.min(10080, (steps.at(-1)?.afterMinutes ?? 15) * 2),
    roles: team ? [] : ['administrator'],
    userIds: [],
    teamIds: [],
    responsibleTeam: team,
    reach: 'lead',
  };
};

/** Teams first, then roles and single people: a team knows who is on call tonight, a list of names does not. */
function AudienceFields<T extends AlertAudience>({ value, context, onChange }: { value: T; context: Context; onChange: (value: T) => void }) {
  const { t } = useI18n();
  const flip = (list: string[], id: string) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
  return (
    <>
      {context.teams.length > 0 && (
        <>
          <label className="check">
            <input type="checkbox" checked={value.responsibleTeam} onChange={() => onChange({ ...value, responsibleTeam: !value.responsibleTeam })} />
            {t('rules.responsibleTeam')}
            <span className="observation__sub">{t('rules.responsibleTeamHint')}</span>
          </label>
          {context.teams.map((x) => (
            <label key={x.id} className="check">
              <input type="checkbox" checked={value.teamIds.includes(x.id)} onChange={() => onChange({ ...value, teamIds: flip(value.teamIds, x.id) })} />
              {t('rules.team').replace('{name}', x.name)}
            </label>
          ))}
          {(value.responsibleTeam || value.teamIds.length > 0) && (
            <label className="field field--narrow">
              <span>{t('rules.reach')}</span>
              <select value={value.reach} onChange={(e) => onChange({ ...value, reach: e.target.value as TeamReach })}>
                {teamReaches.map((x) => (
                  <option key={x} value={x}>
                    {t(`rules.reach.${x}`)}
                  </option>
                ))}
              </select>
            </label>
          )}
        </>
      )}
      {roleNames.map((x) => (
        <label key={x} className="check">
          <input type="checkbox" checked={value.roles.includes(x)} onChange={() => onChange({ ...value, roles: flip(value.roles, x) })} />
          {t(`role.${x}` as MessageKey)}
        </label>
      ))}
      {context.members.map((m) => (
        <label key={m.userId} className="check">
          <input type="checkbox" checked={value.userIds.includes(m.userId)} onChange={() => onChange({ ...value, userIds: flip(value.userIds, m.userId) })} />
          {m.displayName ?? m.email ?? m.userId}
        </label>
      ))}
    </>
  );
}

function RuleForm(props: {
  context: Context;
  input: AlertRuleInput;
  isNew: boolean;
  busy: boolean;
  error: string | null;
  onChange: (input: AlertRuleInput) => void;
  onSubmit: (e: FormEvent) => void;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const { context, input, onChange } = props;
  const set = <K extends keyof AlertRuleInput>(key: K, value: AlertRuleInput[K]) => onChange({ ...input, [key]: value });
  const flip = <T,>(list: T[], value: T) => (list.includes(value) ? list.filter((x) => x !== value) : [...list, value]);
  const setStep = (index: number, step: EscalationStep) =>
    set(
      'escalation',
      input.escalation.map((x, i) => (i === index ? step : x)),
    );

  return (
    <section className="panel" aria-labelledby="rule-form">
      <h2 id="rule-form">{t(props.isNew ? 'rules.add' : 'rules.edit')}</h2>
      <form className="form" onSubmit={props.onSubmit}>
        <label className="field">
          <span>{t('rules.name')}</span>
          <input value={input.name} maxLength={100} onChange={(e) => set('name', e.target.value)} required />
        </label>
        <label className="field field--narrow">
          <span>{t('rules.minPriority')}</span>
          <select value={input.minPriority} onChange={(e) => set('minPriority', e.target.value as AlertPriority)}>
            {alertPriorities.map((p) => (
              <option key={p} value={p}>
                {t(`rules.min.${p}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <fieldset className="roles">
          <legend>{t('rules.products')}</legend>
          <p className="hint">{t('rules.productsHint')}</p>
          {context.products.map((p) => (
            <label key={p.id} className="check">
              <input type="checkbox" checked={input.productIds.includes(p.id)} onChange={() => set('productIds', flip(input.productIds, p.id))} />
              {p.name}
            </label>
          ))}
        </fieldset>
        <fieldset className="roles">
          <legend>{t('rules.people')}</legend>
          <AudienceFields value={input} context={context} onChange={onChange} />
        </fieldset>
        <fieldset className="roles">
          <legend>{t('rules.channelsCol')}</legend>
          {alertChannels.map((c) => (
            <label key={c} className="check">
              <input type="checkbox" checked={input.channels.includes(c)} onChange={() => set('channels', flip(input.channels, c) as AlertChannel[])} />
              {t(`alerts.channel.${c}` as MessageKey)}
              <span className="observation__sub">{t(`rules.channelHint.${c}` as MessageKey)}</span>
              {context.status.channels.some((s) => s.channel === c && !s.available) && <span className="tag tag--unknown">{t('rules.notSetUp')}</span>}
            </label>
          ))}
        </fieldset>
        <label className="field field--narrow">
          <span>{t('rules.fallback')}</span>
          <select value={input.fallback} onChange={(e) => set('fallback', e.target.value)}>
            <option value="">{t('rules.noFallback')}</option>
            <option value="in_app">{t('alerts.channel.in_app')}</option>
            <option value="email">{t('alerts.channel.email')}</option>
          </select>
        </label>
        <div className="steps">
          <h3>{t('rules.escalation')}</h3>
          <p className="hint">{t('rules.escalationHint')}</p>
          {input.escalation.map((step, i) => (
            <fieldset key={i} className="roles">
              <legend>{t('rules.step').replace('{n}', String(i + 1))}</legend>
              <label className="field field--narrow">
                <span>{t('rules.escalateAfter')}</span>
                <input
                  type="number"
                  min={5}
                  max={10080}
                  value={step.afterMinutes}
                  onChange={(e) => setStep(i, { ...step, afterMinutes: Number(e.target.value) || 5 })}
                />
              </label>
              <AudienceFields value={step} context={context} onChange={(value) => setStep(i, value)} />
              <button
                type="button"
                className="button-quiet"
                onClick={() =>
                  set(
                    'escalation',
                    input.escalation.filter((_, x) => x !== i),
                  )
                }
              >
                {t('rules.removeStep').replace('{n}', String(i + 1))}
              </button>
            </fieldset>
          ))}
          {input.escalation.length < maxSteps && (
            <button type="button" className="button-secondary" onClick={() => set('escalation', [...input.escalation, nextStep(input.escalation, context)])}>
              {t('rules.addStep')}
            </button>
          )}
        </div>
        <details className="details" open={Boolean(input.quietFrom) || undefined}>
          <summary>{t('rules.more')}</summary>
          <fieldset className="roles">
            <legend>{t('rules.quiet')}</legend>
            <p className="hint">{t('rules.quietHint')}</p>
            <label className="field field--narrow">
              <span>{t('rules.quietFrom')}</span>
              <input type="time" value={input.quietFrom} onChange={(e) => set('quietFrom', e.target.value)} />
            </label>
            <label className="field field--narrow">
              <span>{t('rules.quietTo')}</span>
              <input type="time" value={input.quietTo} onChange={(e) => set('quietTo', e.target.value)} />
            </label>
            <label className="field field--narrow">
              <span>{t('rules.timeZone')}</span>
              <input value={input.timeZone} onChange={(e) => set('timeZone', e.target.value)} />
            </label>
          </fieldset>
        </details>
        <div className="actions-row">
          <button type="submit" className="button-primary" disabled={props.busy || input.name.trim() === '' || input.channels.length === 0}>
            {t('rules.save')}
          </button>
          <button type="button" className="button-quiet" onClick={props.onCancel}>
            {t('monitoring.cancel')}
          </button>
        </div>
        {props.error && (
          <p className="notice" role="alert">
            {props.error}
          </p>
        )}
      </form>
    </section>
  );
}
