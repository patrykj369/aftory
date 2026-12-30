// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Pick as PickOne } from '../components/PickField';
import { everyPage, largestPage } from '../api/everyPage';
import { useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { alertPriorities, type AlertAudience, type AlertPriority } from '../api/alerts';
import { ApiError } from '../api/client';
import * as flowsApi from '../api/flows';
import { flowActionKinds, type Flow, type FlowAction, type FlowActionKind, type FlowInput, type FlowRun } from '../api/flows';
import * as identityApi from '../api/identity';
import type { Membership } from '../api/identity';
import * as productApi from '../api/products';
import * as teamsApi from '../api/teams';
import * as webhooksApi from '../api/webhooks';
import { AudienceFields, audienceText, type AudienceContext } from '../components/Audience';
import { ConfirmButton } from '../components/ConfirmButton';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type FlowsClient = Pick<typeof flowsApi, 'listFlows' | 'saveFlow' | 'removeFlow' | 'listFlowRuns' | 'previewFlow'> &
  Pick<typeof identityApi, 'listMembers'> &
  Pick<typeof productApi, 'listProducts'> &
  Pick<typeof teamsApi, 'listTeams'> &
  Pick<typeof webhooksApi, 'listWebhooks'>;

const defaultClient: FlowsClient = {
  ...flowsApi,
  listMembers: identityApi.listMembers,
  listProducts: productApi.listProducts,
  listTeams: teamsApi.listTeams,
  listWebhooks: webhooksApi.listWebhooks,
};

type Named = { id: string; name: string };

interface Context extends AudienceContext {
  flows: Flow[];
  triggers: string[];
  maxFlows: number;
  products: Named[];
  /** Null for those who may not see webhooks. */
  webhooks: Named[] | null;
}

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: Context };

const nobody: AlertAudience = { roles: [], userIds: [], teamIds: [], responsibleTeam: false, reach: 'on_call' };
const blank: FlowInput = {
  name: '',
  enabled: true,
  triggers: [],
  minPriority: 'normal',
  productIds: [],
  teamIds: [],
  onlyKev: false,
  actions: [{ kind: 'notify', ...nobody }],
};
const maxActions = 5;

const templates: Record<'late' | 'kev' | 'closed', Partial<FlowInput>> = {
  late: { triggers: ['deadline_missed'], actions: [{ kind: 'notify', ...nobody, responsibleTeam: true, reach: 'lead' }] },
  kev: {
    triggers: ['raised', 'kev_added'],
    onlyKev: true,
    actions: [{ kind: 'notify', ...nobody, responsibleTeam: true, reach: 'everyone', roles: ['administrator'] }, { kind: 'propose_notice' }],
  },
  closed: { triggers: ['resolved'], actions: [{ kind: 'webhook', webhookId: null }] },
};

const audienceOf = (a: FlowAction): AlertAudience => ({
  roles: a.roles ?? [],
  userIds: a.userIds ?? [],
  teamIds: a.teamIds ?? [],
  responsibleTeam: a.responsibleTeam ?? false,
  reach: a.reach ?? 'on_call',
});
const names = (ids: string[], from: Named[]) => ids.map((id) => from.find((x) => x.id === id)?.name ?? '—').join(', ');
const flip = (list: string[], id: string) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
const toInput = ({ name, enabled, triggers, minPriority, productIds, teamIds, onlyKev, actions, revision }: Flow): FlowInput => ({
  name,
  enabled,
  triggers,
  minPriority,
  productIds,
  teamIds,
  onlyKev,
  actions: actions.map(({ kind, teamId, webhookId, ...to }) =>
    kind === 'notify' ? { kind, ...to } : kind === 'hand_over' ? { kind, teamId } : kind === 'webhook' ? { kind, webhookId } : { kind },
  ),
  revision,
});

/** What Aftory does on its own when something happens to an alert (PSCP-150, docs/103). The administrator changes it; the Security Manager reads. */
export function Flows({ tenant, client = defaultClient }: { tenant: Membership; client?: FlowsClient }) {
  const { t } = useI18n();
  const canEdit = hasAnyRole(tenant, 'administrator');
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [editing, setEditing] = useState<{ id: string | null; input: FlowInput } | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ role: 'status' | 'alert'; text: string } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    const s = controller.signal;
    Promise.all([
      client.listFlows(tenant.tenantId, s),
      client.listMembers(tenant.tenantId, s),
      everyPage((c) => client.listProducts(tenant.tenantId, false, c, s, undefined, largestPage)),
      client.listTeams(tenant.tenantId, s),
      canEdit ? client.listWebhooks(tenant.tenantId, s) : null,
    ]).then(
      ([flows, members, products, teams, webhooks]) =>
        setLoad({
          kind: 'ready',
          value: {
            flows: flows.items,
            triggers: flows.triggers,
            maxFlows: flows.maxFlows,
            members: members.filter((m) => m.status === 'active'),
            products: products.map((p) => ({ id: p.id, name: p.name })),
            teams: teams.items.map((x) => ({ id: x.id, name: x.name })),
            webhooks: webhooks?.items.map((x) => ({ id: x.id, name: x.name })) ?? null,
          },
        }),
      () => !s.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, canEdit, version]);

  const run = (call: Promise<unknown>, text: string) => {
    setBusy(true);
    setMessage(null);
    call.then(
      () => {
        setBusy(false);
        setEditing(null);
        setMessage({ role: 'status', text });
        setVersion((v) => v + 1);
      },
      (err: unknown) => {
        setBusy(false);
        const status = err instanceof ApiError ? err.status : 0;
        setMessage({ role: 'alert', text: t(status === 409 ? 'flows.conflict' : status === 400 ? 'flows.invalid' : 'rules.failed') });
      },
    );
  };

  const save = (e: FormEvent) => {
    e.preventDefault();
    if (editing) run(client.saveFlow(tenant.tenantId, editing.id, editing.input), t('flows.saved').replace('{name}', editing.input.name));
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('nav.flows')}</h1>
        <p className="lead">{t('flows.lead')}</p>
        {load.kind === 'ready' && canEdit && !editing && load.value.flows.length < load.value.maxFlows && (
          <div className="page-add">
            <button type="button" className="button-primary" onClick={() => setEditing({ id: null, input: blank })}>
              {t('flows.add')}
            </button>
          </div>
        )}
      </header>
      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {message && (
        <p className="notice" role={message.role}>
          {message.text}
        </p>
      )}
      {load.kind === 'ready' && (
        <>
          {editing && (
            <FlowForm
              key={editing.id ?? 'new'}
              tenant={tenant}
              client={client}
              context={load.value}
              input={editing.input}
              isNew={editing.id === null}
              busy={busy}
              onChange={(input) => setEditing({ ...editing, input })}
              onSubmit={save}
              onCancel={() => {
                setEditing(null);
                setMessage(null);
              }}
            />
          )}
          {load.value.flows.length === 0 && !editing && (
            <section className="panel">
              <p>{t('flows.none')}</p>
              <p className="hint">{t('flows.noneHint')}</p>
            </section>
          )}
          {load.value.flows.map((flow) => (
            <FlowCard key={flow.id} flow={flow} tenant={tenant} context={load.value} client={client}>
              {canEdit && (
                <>
                  <button type="button" className="button-quiet" disabled={busy} onClick={() => setEditing({ id: flow.id, input: toInput(flow) })}>
                    {t('rules.edit')}
                  </button>
                  <button
                    type="button"
                    className="button-quiet"
                    disabled={busy}
                    onClick={() =>
                      run(
                        client.saveFlow(tenant.tenantId, flow.id, { enabled: !flow.enabled, revision: flow.revision }),
                        t('flows.saved').replace('{name}', flow.name),
                      )
                    }
                  >
                    {t(flow.enabled ? 'rules.disable' : 'rules.enable')}
                  </button>
                  <ConfirmButton
                    label={t('rules.remove')}
                    question={t('flows.removeAsk').replace('{name}', flow.name)}
                    consequence={t('flows.removeHint')}
                    disabled={busy}
                    onConfirm={() => run(client.removeFlow(tenant.tenantId, flow.id), t('flows.removed').replace('{name}', flow.name))}
                  />
                </>
              )}
            </FlowCard>
          ))}
        </>
      )}
    </>
  );
}

/** One flow read from left to right: when, if, then. Its history is read only when somebody asks for it. */
function FlowCard({ flow, tenant, context, client, children }: { flow: Flow; tenant: Membership; context: Context; client: FlowsClient; children: ReactNode }) {
  const { t, tn, formatDateTime } = useI18n();
  const [runs, setRuns] = useState<FlowRun[] | 'loading' | 'failed' | null>(null);
  const conditions = [
    ...(flow.minPriority === 'normal' ? [] : [t(`rules.min.${flow.minPriority}`)]),
    ...(flow.onlyKev ? [t('flows.onlyKev')] : []),
    ...(flow.productIds.length > 0 ? [t('flows.products').replace('{names}', names(flow.productIds, context.products))] : []),
    ...(flow.teamIds.length > 0 ? [t('flows.teams').replace('{names}', names(flow.teamIds, context.teams))] : []),
  ];
  const detail = (a: FlowAction) =>
    a.kind === 'notify'
      ? audienceText(audienceOf(a), context, t)
      : a.kind === 'hand_over'
        ? (context.teams.find((x) => x.id === a.teamId)?.name ?? t('flows.gone'))
        : a.kind === 'webhook' && context.webhooks
          ? (context.webhooks.find((x) => x.id === a.webhookId)?.name ?? t('flows.gone'))
          : null;
  const show = () => {
    setRuns('loading');
    client.listFlowRuns(tenant.tenantId, flow.id).then(
      (list) => setRuns(list.items),
      () => setRuns('failed'),
    );
  };

  return (
    <section className={`panel flow ${flow.enabled ? '' : 'flow--off'}`} aria-labelledby={`flow-${flow.id}`}>
      <header className="flow__head">
        <h2 id={`flow-${flow.id}`}>{flow.name}</h2>
        <span className={`tag ${flow.enabled ? 'tag--verified' : 'tag--unknown'}`}>{t(flow.enabled ? 'flows.on' : 'flows.off')}</span>
      </header>
      <div className="flow__line">
        <div className="flow__part">
          <span className="hint">{t('flows.when')}</span>
          <ul>
            {flow.triggers.map((x) => (
              <li key={x}>{t(`flows.trigger.${x}` as MessageKey)}</li>
            ))}
          </ul>
        </div>
        <div className="flow__part">
          <span className="hint">{t('flows.if')}</span>
          <ul>{conditions.length === 0 ? <li>{t('flows.always')}</li> : conditions.map((x) => <li key={x}>{x}</li>)}</ul>
        </div>
        <div className="flow__part flow__part--then">
          <span className="hint">{t('flows.then')}</span>
          <ul>
            {flow.actions.map((a, i) => (
              <li key={i}>
                <strong>{t(`flows.kind.${a.kind}`)}</strong>
                {detail(a) && <span className="hint block">{detail(a)}</span>}
              </li>
            ))}
          </ul>
        </div>
      </div>
      <p className="hint">
        {flow.lastRunAt
          ? `${tn('flows.ran', flow.runsIn30Days)}, ${t('flows.last').replace('{time}', formatDateTime(new Date(flow.lastRunAt)))}`
          : t('flows.never')}
      </p>
      <div className="actions-row">
        {flow.lastRunAt && (
          <button type="button" className="button-quiet" disabled={runs === 'loading'} onClick={() => (Array.isArray(runs) ? setRuns(null) : show())}>
            {t(Array.isArray(runs) ? 'flows.hide' : 'flows.history')}
          </button>
        )}
        {children}
      </div>
      {runs === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {Array.isArray(runs) && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('alerts.when')}</th>
                <th scope="col">{t('flows.alert')}</th>
                <th scope="col">{t('flows.when')}</th>
                <th scope="col">{t('flows.then')}</th>
              </tr>
            </thead>
            <tbody>
              {runs.map((r) => (
                <tr key={r.id}>
                  <td data-label={t('alerts.when')}>
                    <time dateTime={r.at}>{formatDateTime(new Date(r.at))}</time>
                  </td>
                  <td data-label={t('flows.alert')}>
                    <Link href={`/security-alerts/${r.alertId}`} className="mono">
                      {r.vulnerabilityId}
                    </Link>
                    <span className="hint block">{r.productName}</span>
                  </td>
                  <td data-label={t('flows.when')}>{t(`flows.trigger.${r.trigger}` as MessageKey)}</td>
                  <td data-label={t('flows.then')}>
                    {r.results.map((x, i) => (
                      <span key={i} className="block">
                        {t(`flows.kind.${x.kind}`)}: {t(`flows.result.${x.outcome}`).toLowerCase()}
                        {x.reason && `, ${t(`flows.reason.${x.reason}` as MessageKey)}`}
                        {x.people > 0 && `, ${t('flows.result.people').replace('{n}', String(x.people))}`}
                      </span>
                    ))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function FlowForm({
  tenant,
  client,
  context,
  input,
  isNew,
  busy,
  onChange,
  onSubmit,
  onCancel,
}: {
  tenant: Membership;
  client: FlowsClient;
  context: Context;
  input: FlowInput;
  isNew: boolean;
  busy: boolean;
  onChange: (input: FlowInput) => void;
  onSubmit: (e: FormEvent) => void;
  onCancel: () => void;
}) {
  const { t, tn } = useI18n();
  const [preview, setPreview] = useState<number | null>(null);
  const { triggers, minPriority, productIds, teamIds, onlyKev } = input;
  const question = JSON.stringify({ triggers, minPriority, productIds, teamIds, onlyKev });

  useEffect(() => {
    const asked = JSON.parse(question) as Parameters<FlowsClient['previewFlow']>[1];
    if (asked.triggers.length === 0) return;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      client.previewFlow(tenant.tenantId, asked, controller.signal).then(
        (x) => setPreview(x.eventsIn30Days),
        () => !controller.signal.aborted && setPreview(null),
      );
    }, 300);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [client, tenant.tenantId, question]);

  const setAction = (index: number, action: FlowAction) => onChange({ ...input, actions: input.actions.map((x, i) => (i === index ? action : x)) });
  const ofKind = (kind: FlowActionKind): FlowAction => (kind === 'notify' ? { kind, ...nobody, responsibleTeam: context.teams.length > 0 } : { kind });
  const chooser = (label: MessageKey, from: Named[], value: string | null | undefined, empty: MessageKey, change: (id: string) => void) =>
    from.length === 0 ? (
      <p className="hint">{t(empty)}</p>
    ) : (
      <label className="field field--narrow">
        <span>{t(label)}</span>
        <PickOne value={value ?? ''} required all={t('flows.choose')} options={from.map((x) => ({ value: x.id, label: x.name }))} onChange={(v) => change(v)} />
      </label>
    );
  const checks = (legend: MessageKey, from: Named[], key: 'productIds' | 'teamIds') =>
    from.length > 0 && (
      <fieldset className="roles">
        <legend>{t(legend).replace(': {names}', '')}</legend>
        {from.map((x) => (
          <label key={x.id} className="check">
            <input type="checkbox" checked={input[key].includes(x.id)} onChange={() => onChange({ ...input, [key]: flip(input[key], x.id) })} />
            {x.name}
          </label>
        ))}
      </fieldset>
    );

  return (
    <section className="panel" aria-labelledby="flow-form">
      <h2 id="flow-form">{t(isNew ? 'flows.add' : 'flows.editTitle')}</h2>
      {isNew && (
        <div className="flow__templates" role="group" aria-label={t('flows.templates')}>
          <span className="hint">{t('flows.templates')}</span>
          {(['late', 'kev', 'closed'] as const).map((x) => (
            <button key={x} type="button" className="button-quiet" onClick={() => onChange({ ...blank, ...templates[x], name: t(`flows.template.${x}`) })}>
              {t(`flows.template.${x}`)}
            </button>
          ))}
        </div>
      )}
      <form className="form" onSubmit={onSubmit}>
        <label className="field">
          <span>{t('flows.name')}</span>
          <input value={input.name} maxLength={100} onChange={(e) => onChange({ ...input, name: e.target.value })} required />
        </label>
        <fieldset className="roles roles--grid">
          <legend>{t('flows.when')}</legend>
          {context.triggers.map((x) => (
            <label key={x} className="check">
              <input type="checkbox" checked={triggers.includes(x)} onChange={() => onChange({ ...input, triggers: flip(triggers, x) })} />
              {t(`flows.trigger.${x}` as MessageKey)}
            </label>
          ))}
        </fieldset>
        <fieldset className="roles">
          <legend>{t('flows.if')}</legend>
          <label className="field field--narrow">
            <span>{t('rules.minPriority')}</span>
            <select value={minPriority} onChange={(e) => onChange({ ...input, minPriority: e.target.value as AlertPriority })}>
              {alertPriorities.map((p) => (
                <option key={p} value={p}>
                  {t(`rules.min.${p}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="check">
            <input type="checkbox" checked={onlyKev} onChange={() => onChange({ ...input, onlyKev: !onlyKev })} />
            {t('flows.onlyKev')}
          </label>
          {checks('flows.products', context.products, 'productIds')}
          {checks('flows.teams', context.teams, 'teamIds')}
        </fieldset>
        {triggers.length > 0 && preview !== null && (
          <p className="notice" role="status">
            {tn('flows.preview', preview)}
          </p>
        )}
        <div className="steps">
          <h3>{t('flows.then')}</h3>
          {input.actions.map((a, i) => (
            <fieldset key={i} className="roles">
              <legend>{t('flows.action').replace('{n}', String(i + 1))}</legend>
              <label className="field field--narrow">
                <span className="visually-hidden">{t('flows.action').replace('{n}', String(i + 1))}</span>
                <select value={a.kind} onChange={(e) => setAction(i, ofKind(e.target.value as FlowActionKind))}>
                  {flowActionKinds.map((kind) => (
                    <option key={kind} value={kind}>
                      {t(`flows.kind.${kind}`)}
                    </option>
                  ))}
                </select>
              </label>
              {a.kind === 'notify' && (
                <>
                  <p className="hint">{t('flows.notifyHint')}</p>
                  <AudienceFields value={audienceOf(a)} context={context} onChange={(to) => setAction(i, { kind: 'notify', ...to })} />
                </>
              )}
              {a.kind === 'hand_over' &&
                chooser('flows.team', context.teams, a.teamId, 'flows.noTeams', (teamId) => setAction(i, { kind: 'hand_over', teamId }))}
              {a.kind === 'webhook' && (
                <>
                  <p className="hint">{t('flows.webhookHint')}</p>
                  {chooser('flows.webhook', context.webhooks ?? [], a.webhookId, 'flows.noWebhooks', (webhookId) =>
                    setAction(i, { kind: 'webhook', webhookId }),
                  )}
                </>
              )}
              {a.kind === 'propose_notice' && <p className="hint">{t('flows.noticeHint')}</p>}
              {input.actions.length > 1 && (
                <button type="button" className="button-quiet" onClick={() => onChange({ ...input, actions: input.actions.filter((_, x) => x !== i) })}>
                  {t('flows.removeAction').replace('{n}', String(i + 1))}
                </button>
              )}
            </fieldset>
          ))}
          {input.actions.length < maxActions && (
            <button type="button" className="button-secondary" onClick={() => onChange({ ...input, actions: [...input.actions, ofKind('notify')] })}>
              {t('flows.addAction')}
            </button>
          )}
        </div>
        <div className="actions-row">
          <button type="submit" className="button-primary" disabled={busy}>
            {t('flows.save')}
          </button>
          <button type="button" className="button-quiet" disabled={busy} onClick={onCancel}>
            {t('members.cancel')}
          </button>
        </div>
      </form>
    </section>
  );
}
