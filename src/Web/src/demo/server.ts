// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The server of the browser demo (PSCP-127, docs/96): it answers from a recording of the real API made by
// tests/IntegrationTests/DemoRecording.cs. Every security state in it was decided by the real engine; nothing here computes
// one. The few things a visitor may change are notes and tasks; they live in memory and are gone after a reload.
import { plain } from '../components/listOrder';
import { alertPriorities, type AlertDetail, type AlertEvent, type SecurityAlert } from '../api/alerts';
import type { FlowInput, FlowList } from '../api/flows';
import type { TeamList } from '../api/teams';
import type { CampaignDetail, CampaignList, CampaignTask, Communication } from '../api/campaigns';
import type { Me } from '../api/identity';
import type { CatalogAction, CompanyPlanner, Plan } from '../api/planner';
import type { Overview } from '../api/reports';
import { sorted } from '../components/listOrder';
import type { Locale } from '../i18n/core';

export interface Recording {
  recordedAt: string;
  /** What the people of the invented company typed, with its Polish version. */
  polish: Record<string, string>;
  /** Plans the real planner computed, by "campaign|customer contact|offline reports|minutes" (no minutes: no limit). */
  plans: Record<string, Plan>;
  /** Answers by address, without /api/v1/. */
  get: Record<string, unknown>;
}

/** Why the demo refused: something it does not do, or a file it does not hold. */
export type Refusal = 'action' | 'file';

export interface Answer {
  status: number;
  body?: unknown;
  refused?: Refusal;
}

type Item = Record<string, unknown>;

const day = 86_400_000;
const hour = 3_600_000;

/**
 * Moves the recorded three months so that they end now. Older dates are facts about the world (when an advisory came out)
 * and stay; so do the release notes of Aftory itself.
 */
export function movedTo(now: number, text: string): Recording {
  const recordedAt = Date.parse(/"recordedAt":"([^"]+)"/.exec(text)?.[1] ?? '');
  const shift = now - recordedAt;
  const days = Math.round(shift / day) * day;
  const ours = (at: number) => at > recordedAt - 200 * day;
  const lines = text.split('\n').map((line) =>
    line.startsWith('"system/release-notes')
      ? line
      : line.replace(/\b(\d{4}-\d\d-\d\d)(T\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d))?(?![\d-])/g, (whole, date: string, time?: string) => {
          const at = Date.parse(time ? whole : date);
          if (Number.isNaN(at) || !ours(at)) return whole;
          // A turn on call changes at a full hour, whatever minute the recording is watched at.
          return time
            ? new Date(line.startsWith('"teams"') ? Math.round((at + shift) / hour) * hour : at + shift).toISOString()
            : new Date(at + days).toISOString().slice(0, 10);
        }),
  );
  return JSON.parse(lines.join('\n')) as Recording;
}

/** One name for an address, whatever the order of its parameters. */
function nameOf(path: string, params: [string, string][]): string {
  const query = params
    .map(([k, v]) => `${k}=${v}`)
    .sort()
    .join('&');
  return query ? `${path}?${query}` : path;
}

/** Filters that only narrow a list of the recording. Scopes (product, customer) were recorded, as totals depend on them. */
const narrowing: { path: RegExp; fields: Record<string, (item: Item, wanted: string) => boolean> }[] = [
  { path: /^exposures$/, fields: { state: is('state'), concerned: () => true } },
  {
    path: /^fleet$/,
    fields: {
      freshness: is('freshness'),
      consistency: is('consistency'),
      support: is('supportState'),
      update: is('updateState'),
      environment: is('environment'),
      vulnerability: (i, wanted) => (i.vulnerabilities as Item | null)?.state === wanted,
      q: (i, wanted) => says(wanted, i.installationExternalId, nameIn(i.customer), nameIn(i.product)),
    },
  },
  {
    path: /^known-issues$/,
    fields: {
      q: (i, wanted) => holds(i.issue as Item, wanted),
      productId: (i, wanted) => ((i.issue as Item).product as Item).id === wanted,
      category: (i, wanted) => ((i.issue as Item).content as Item).category === wanted,
      severity: (i, wanted) => ((i.issue as Item).content as Item).severity === wanted,
      status: (i, wanted) => (i.issue as Item).status === wanted,
    },
  },
  { path: /^known-issues\/[^/]+\/impact$/, fields: { group: is('group') } },
  { path: /^products\/[^/]+\/upgrade-readiness$/, fields: { group: is('outcome') } },
  { path: /^security-alerts$/, fields: { state: among('state') } },
  { path: /^advisory-matches$/, fields: { state: among('state') } },
  { path: /^customer-notices$/, fields: { state: (n, wanted) => among('state')(n.notice as Item, wanted) } },
  {
    path: /^vulnerabilities$/,
    fields: { q: holds, severity: (v, wanted) => (v.severity ?? 'unknown') === wanted, exploited: (v) => Boolean((v.exploitation as Item | null)?.kev) },
  },
  { path: /^(customers|products)$/, fields: { q: (i, wanted) => says(wanted, i.name, i.externalId) } },
  { path: /^installations$/, fields: { status: is('status'), productId: is('productId') } },
  {
    path: /^releases\/[^/]+\/findings$/,
    fields: { severity: is('severity'), state: (f, wanted) => (f.notReportedSince === null) === (wanted === 'reported'), q: holds },
  },
  { path: /^sbom-revisions\/[^/]+\/components$/, fields: { q: holds } },
  { path: /^sources\/[^/]+\/observations$/, fields: { validation: is('validation') } },
  { path: /^api-tokens$/, fields: { all: () => true } },
  { path: /^drill\/components$/, fields: { search: (c, wanted) => says(wanted, c.name) } },
];

/** Orders worked out here; the order of work (urgency) needs the engine, so it was recorded. */
const orders: Record<string, Record<string, (item: Item) => string | number | null>> = {
  fleet: {
    name: (i) => String(i.installationExternalId),
    customer: (i) => nameIn(i.customer),
    product: (i) => nameIn(i.product),
  },
  vulnerabilities: {
    severity: (v) => ['critical', 'high', 'medium', 'low', 'unknown', 'none'].indexOf(String(v.severity ?? 'unknown')),
    identifier: (v) => String(v.vulnerabilityId),
    last_reported: (v) => (v.lastReportedAt ? -Date.parse(String(v.lastReportedAt)) : null),
  },
};

const nameIn = (ref: unknown) => String((ref as { name?: string } | null)?.name ?? '');

const says = (wanted: string, ...texts: unknown[]) => texts.some((text) => plain(String(text)).includes(plain(wanted)));

function is(field: string) {
  return (item: Item, wanted: string) => item[field] === wanted;
}

function among(field: string) {
  return (item: Item, wanted: string) => wanted.split(',').includes(String(item[field]));
}

function holds(item: Item, wanted: string) {
  return plain(JSON.stringify(item)).includes(plain(wanted));
}

const files = /\/(export|document|template|templates\/.*|revisions\/\d+)$/;

export function createServer(recording: Recording, locale: () => Locale, now: () => Date = () => new Date()) {
  const kept = new Map<string, unknown>();
  // The recording asks for whole lists, with the state of known vulnerabilities; how much of one a page takes is decided below.
  const paging = ['limit', 'cursor', 'vulnerabilities'];
  for (const [address, answer] of Object.entries(recording.get)) {
    const [path = '', query = ''] = address.split('?', 2);
    const drop = [...paging, ...(/^(security-alerts|advisory-matches)$/.test(path) ? ['state'] : [])];
    kept.set(
      nameOf(
        path,
        [...new URLSearchParams(query)].filter(([k]) => !drop.includes(k)),
      ),
      answer,
    );
  }

  const polish = new Map(Object.entries(recording.polish));
  const said = (text: string) =>
    polish.get(text) ??
    text
      .split(' · ')
      .map((part) => polish.get(part) ?? part)
      .join(' · ');
  const inLanguage = (body: unknown): unknown => {
    if (locale() !== 'pl') return body;
    return JSON.parse(JSON.stringify(body), (_, value: unknown) => (typeof value === 'string' ? said(value) : value));
  };

  const at = <T>(address: string) => kept.get(address) as T;
  const me = at<Me>('me').user;
  let made = 0;
  const newId = () => `00000000-0000-4000-8000-${String(++made).padStart(12, '0')}`;

  /** The components each vulnerability was found in, read from the recorded reports. */
  const components = new Map<string, Set<string>>();
  for (const [address, answer] of kept)
    if (/^releases\/[^/]+\/findings$/.test(address))
      for (const f of (answer as { items: { vulnerabilityId: string; component: { name: string } }[] }).items)
        components.set(f.vulnerabilityId, (components.get(f.vulnerabilityId) ?? new Set()).add(f.component.name));

  /** The search over all records, from the lists of the recording: it finds names and says nothing of anybody's state. */
  function search(q: string): Answer {
    const all = (address: string) => at<{ items: Item[] } | undefined>(address)?.items ?? [];
    const releases = [...kept].flatMap(([address, answer]) => (/^releases\/[^/]+$/.test(address) ? [answer as Item] : []));
    const productOf = new Map(all('products?includeArchived=true').map((p) => [p.id, String(p.name)]));
    const servers = (installation: string) => all(`installations/${installation}/nodes`).map((n) => n.externalId);
    const kinds: [kind: string, records: { id: unknown; title: unknown; context: unknown[]; by?: unknown[] }[]][] = [
      [
        'vulnerability',
        all('vulnerabilities?filter=all').map((v) => ({
          id: v.vulnerabilityId,
          title: v.vulnerabilityId,
          context: [...(components.get(String(v.vulnerabilityId)) ?? [])].slice(0, 1),
          by: [...(components.get(String(v.vulnerabilityId)) ?? [])],
        })),
      ],
      [
        'known_issue',
        all('known-issues')
          .map((i) => i.issue as Item)
          .map((i) => {
            const title = (i.content as { title: string }).title;
            return { id: i.id, title, context: [i.externalId, nameIn(i.product)], by: [i.externalId] };
          }),
      ],
      [
        'installation',
        all('installations?includeDecommissioned=true').map((i) => ({
          id: i.id,
          title: i.externalId,
          context: [i.customerName, i.productName],
          by: [i.customerName, ...servers(String(i.id))],
        })),
      ],
      ['customer', all('customers?includeArchived=true').map((c) => ({ id: c.id, title: c.name, context: [c.externalId], by: [c.externalId] }))],
      ['product', all('products?includeArchived=true').map((p) => ({ id: p.id, title: p.name, context: [p.externalId], by: [p.externalId] }))],
      ['release', releases.map((r) => ({ id: r.id, title: r.releaseExternalId, context: [productOf.get(r.productId), r.versionLabel], by: [r.versionLabel] }))],
      [
        'campaign',
        all('campaigns')
          .map((c) => c.campaign as Item)
          .map((c) => {
            const about = (c.subject as { identifier: string }).identifier;
            return { id: c.id, title: c.title, context: [about, c.productName], by: [about] };
          }),
      ],
    ];
    const groups = kinds.flatMap(([kind, records]) => {
      const found = records.filter((r) => says(q, r.title, said(String(r.title)), ...(r.by ?? [])));
      const items = found.slice(0, 6).map(({ id, title, context }) => ({ id, title, context: context.filter(Boolean) }));
      return items.length > 0 ? [{ kind, total: found.length, items }] : [];
    });
    return { status: 200, body: { query: q, groups } };
  }

  function read(path: string, params: URLSearchParams): Answer {
    // A website holds no files of a release.
    if (path === 'measurement-tools' || path === 'connect-tools') return { status: 200, body: { items: [] } };
    if (path === 'search') return search((params.get('q') ?? '').trim());
    const order = orders[path]?.[params.get('sort') ?? ''];
    const reverse = params.get('desc') === 'true';
    // What was not recorded in an order of its own is sorted below; a backlog always comes by urgency.
    if (order || params.get('backlog') === 'true' || params.get('sort') === 'work') params.delete('sort');
    params.delete('desc');
    if (path === 'installations' && params.has('status')) params.set('includeDecommissioned', 'true');
    const rule = narrowing.find((n) => n.path.test(path));
    const narrow = [...params].filter(([k]) => rule && k in rule.fields);
    const found = kept.get(
      nameOf(
        path,
        [...params].filter(([k]) => !paging.includes(k) && !(rule && k in rule.fields)),
      ),
    );
    // A drill needs the engine: those without a range and with a fix in a version somebody ships were recorded.
    if (found === undefined && path === 'drill') {
      const field = params.has('introduced') ? 'introduced' : 'fixedIn';
      return { status: 400, body: { title: 'Not recorded', errors: { [field]: ['Not recorded'] } }, refused: 'action' };
    }
    // A release after its end of support is a target only for somebody who means it (docs/115 §6).
    if (found === undefined && /\/upgrade-(readiness|path)$/.test(path) && kept.has(nameOf(path, [...params, ['allowUnsupported', 'true']])))
      return { status: 409, body: { detail: 'Support of this release has ended.', code: 'target_support_ended' } };
    // Nobody in the invented company entered a version by hand; its servers are measured.
    if (found === undefined && /^installations\/[^/]+\/declared-versions$/.test(path)) return { status: 200, body: { items: [] } };
    // A vulnerability nobody has assessed in a release has an empty history.
    const unassessed = found === undefined && /^(releases\/[^/]+)\/assessments\/([^/]+)$/.exec(path);
    if (unassessed && kept.has(unassessed[1] ?? ''))
      return { status: 200, body: { vulnerabilityId: decodeURIComponent(unassessed[2] ?? ''), latestRevision: 0, revisions: [] } };
    if (found === undefined) return files.test(path) ? { status: 404, refused: 'file' } : { status: 404 };
    if (narrow.length === 0 && !params.has('limit') && !order && !reverse) return { status: 200, body: found };

    const list = found as { items?: Item[]; page?: object; matching?: number };
    if (!list.items) return { status: 200, body: found };
    const inComponent = (i: Item, [k, v]: [string, string]) =>
      k === 'q' && path === 'vulnerabilities' && says(v, ...(components.get(String(i.vulnerabilityId)) ?? []));
    // Which products hold a record of the vulnerability is in the recorded page itself.
    const recorded = (found as { concerned?: { products: { id: string }[] } }).concerned?.products.map((p) => p.id);
    const inPart = (i: Item) =>
      path !== 'exposures' || !params.has('concerned') || recorded?.includes((i.product as { id: string }).id) === (params.get('concerned') === 'true');
    const items = sorted(
      list.items.filter((i) => inPart(i) && narrow.every((f) => rule?.fields[f[0]]?.(i, f[1]) || inComponent(i, f))),
      order,
      reverse,
    );
    const from = Number(params.get('cursor') ?? 0);
    const to = from + Number(params.get('limit') ?? items.length);
    const nextCursor = to < items.length ? String(to) : null;
    return {
      status: 200,
      body: {
        ...list,
        items: items.slice(from, to),
        ...(list.page && { page: { ...list.page, total: items.length, nextCursor } }),
        ...('matching' in list && { matching: items.length, nextCursor }),
        // Where the answer counts both, one is of everybody and only the other of what is listed.
        ...('total' in list && !('groups' in list) && { total: items.length }),
      },
    };
  }

  // ---- What a visitor may change: who looks at an alert, tasks, contacts and an approved plan. No security state. ----

  function alert(id: string, change: (a: SecurityAlert) => { kind: string; note: string | null; teamName?: string }[]): Answer {
    const detail = at<AlertDetail | undefined>(`security-alerts/${id}`);
    if (!detail) return { status: 404 };
    const time = now().toISOString();
    const events = change(detail.alert).map((e) => ({
      ...e,
      at: time,
      revision: detail.alert.revision,
      priority: detail.alert.priority,
      reasons: detail.alert.priorityReasons,
      releases: detail.alert.releases,
      actor: me.id,
    }));
    detail.events.push(...(events as AlertDetail['events']));
    const { state } = detail.alert;
    detail.alert.deadlines =
      state === 'resolved' ? [] : detail.alert.deadlines.map((d) => (d.step === 'acknowledge' && state === 'acknowledged' ? { ...d, state: 'done' } : d));
    const list = at<{ items: SecurityAlert[] }>('security-alerts').items;
    const row = list.find((a) => a.id === id);
    if (row) Object.assign(row, detail.alert);
    return { status: 200, body: detail };
  }

  function countTasks(campaignId: string) {
    const open = at<CampaignDetail>(`campaigns/${campaignId}`).tasks.filter((t) => t.status === 'open' || t.status === 'in_progress').length;
    for (const list of ['campaigns', 'campaigns?sort=priority'])
      for (const c of at<CampaignList>(list).items) if (c.campaign.id === campaignId) c.openTasks = open;
    for (const c of at<Overview>('overview').campaigns) if (c.id === campaignId) c.openTasks = open;
  }

  function addTask(campaignId: string, input: Partial<CampaignTask>): CampaignTask {
    const time = now().toISOString();
    const task: CampaignTask = {
      id: newId(),
      campaignId,
      installationId: input.installationId ?? null,
      type: input.type ?? 'analysis',
      title: input.title ?? '',
      ownerRef: input.ownerRef ?? null,
      dueAt: input.dueAt ?? null,
      status: 'open',
      result: null,
      createdAt: time,
      updatedAt: time,
      completedAt: null,
      planId: input.planId ?? null,
    };
    at<CampaignDetail>(`campaigns/${campaignId}`).tasks.push(task);
    countTasks(campaignId);
    return task;
  }

  function plan(campaignId: string, settings: { minutesBudget?: number; allowCustomerContact: boolean; allowOfflineReports: boolean }): Answer {
    const key = `${campaignId}|${settings.allowCustomerContact}|${settings.allowOfflineReports}|`;
    const whole = recording.plans[key];
    if (!whole) return { status: 404 };
    // Every action takes a multiple of 15 minutes, so a limit between two of them gives the plan of the lower one.
    const budget = settings.minutesBudget ?? null;
    const found = budget === null || budget >= (whole.expectedMinutes ?? 0) ? whole : recording.plans[`${key}${Math.floor(budget / 15) * 15}`];
    if (!found) return { status: 404 };
    const time = now().toISOString();
    const made: Plan = { ...structuredClone(found), id: newId(), minutesBudget: budget, createdAt: time, computedAt: time };
    kept.set(`plans/${made.id}`, made);
    at<{ items: Plan[] }>(`campaigns/${campaignId}/plans`).items.unshift({ ...made, snapshot: null, result: null });
    return { status: 202, body: { plan: made } };
  }

  function approve(planId: string): Answer {
    const p = at<Plan | undefined>(`plans/${planId}`);
    if (!p?.snapshot || !p.result) return { status: 404 };
    const actions = at<{ items: CatalogAction[] }>('actions').items;
    const { snapshot } = p;
    const before = at<CampaignDetail>(`campaigns/${p.campaignId}`).tasks.length;
    const tasks = p.result.steps.map((step) => {
      const where = snapshot.gaps.find((g) => g.installationId === step.installationId)?.installationExternalId;
      const title = step.installationId && where ? `${step.actionName} · ${where}` : step.actionName;
      const open = at<CampaignDetail>(`campaigns/${p.campaignId}`).tasks.find(
        (t) => t.planId && t.title === title && (t.status === 'open' || t.status === 'in_progress'),
      );
      return (
        open ??
        addTask(p.campaignId, {
          type: snapshot.candidates.find((c) => c.id === step.candidateId)?.requiresCustomerContact ? 'contact' : 'verification',
          title,
          installationId: step.installationId,
          ownerRef: actions.find((a) => a.id === step.actionId)?.ownerRef,
          planId: p.id,
        })
      );
    });
    const created = at<CampaignDetail>(`campaigns/${p.campaignId}`).tasks.length - before;
    const approvedAt = now().toISOString();
    p.approvedAt = approvedAt;
    for (const row of at<{ items: Plan[] }>(`campaigns/${p.campaignId}/plans`).items) if (row.id === planId) row.approvedAt = approvedAt;
    return { status: 200, body: { plan: p, tasks, created, reused: tasks.length - created } };
  }

  /** One task per check of the chosen selection, in the campaign it answers that is due first (docs/99). */
  function approveCompany(input: { minutesBudget: number; allowCustomerContact: boolean; allowOfflineReports: boolean; campaignId?: string }): Answer {
    const view = at<CompanyPlanner>(
      nameOf('planner', [
        ['allowCustomerContact', String(input.allowCustomerContact)],
        ['allowOfflineReports', String(input.allowOfflineReports)],
        ...(input.campaignId ? [['campaignId', input.campaignId] as [string, string]] : []),
      ]),
    );
    const point = view.points.reduce((a, b) => (b.budgetMinutes <= input.minutesBudget ? b : a));
    const campaignOf = new Map(view.gaps.map((g) => [g.id, g.campaignId]));
    const planId = newId();
    let created = 0;
    const tasks = point.checkIds.flatMap((id) => {
      const check = view.checks.find((c) => c.id === id);
      const answers = new Set(check?.gapIds.map((g) => campaignOf.get(g)));
      const campaign = view.campaigns.find((c) => answers.has(c.id));
      if (!check || !campaign) return [];
      const title = check.installationExternalId ? `${check.actionName} · ${check.installationExternalId}` : check.actionName;
      const open = view.campaigns
        .filter((c) => answers.has(c.id))
        .flatMap((c) => at<CampaignDetail>(`campaigns/${c.id}`).tasks)
        .find((x) => x.title === title && (x.status === 'open' || x.status === 'in_progress'));
      if (open) return [open];
      created++;
      return [
        addTask(campaign.id, {
          type: check.requiresCustomerContact ? 'contact' : 'verification',
          title,
          installationId: check.installationId,
          ownerRef: check.ownerRef,
        }),
      ];
    });
    return { status: 200, body: { planId, tasks, created, reused: tasks.length - created } };
  }

  /** Events of the recorded alerts that a flow like this one waits for, from the last 30 days. */
  function wouldRun(asked: Partial<FlowInput>): number {
    const urgent: string[] = alertPriorities;
    const since = now().getTime() - 30 * 24 * 3_600_000;
    let count = 0;
    for (const [address, answer] of kept) {
      if (!/^security-alerts\/[0-9a-f-]{36}$/.test(address)) continue;
      const { alert: a, events } = answer as { alert: { productId: string }; events: AlertEvent[] };
      count += events.filter(
        (e) =>
          Date.parse(e.at) >= since &&
          asked.triggers?.includes(e.kind) &&
          urgent.indexOf(e.priority) <= urgent.indexOf(asked.minPriority ?? 'normal') &&
          (!asked.onlyKev || e.reasons.includes('kev')) &&
          (!asked.productIds?.length || asked.productIds.includes(a.productId)) &&
          (!asked.teamIds?.length || (e.teamId && asked.teamIds.includes(e.teamId))),
      ).length;
    }
    return count;
  }

  function flow(method: string, id: string, body: Item): Answer {
    const flows = at<FlowList>('alert-flows').items;
    const time = now().toISOString();
    const found = flows.find((x) => x.id === id);
    if (method === 'POST') {
      const made = { ...(body as unknown as FlowInput), id: newId(), revision: 1, updatedAt: time, runsIn30Days: 0, lastRunAt: null };
      flows.push(made);
      return { status: 201, body: made };
    }
    if (!found) return { status: 404 };
    if (method === 'DELETE') {
      flows.splice(flows.indexOf(found), 1);
      return { status: 204 };
    }
    Object.assign(found, body, { revision: found.revision + 1, updatedAt: time });
    return { status: 200, body: found };
  }

  function write(method: string, path: string, body: Item): Answer {
    const [, id = '', step] = /^[a-z-]+\/([^/]+)(?:\/(.+))?$/.exec(path) ?? [];
    const time = now().toISOString();
    if (path === 'system/release-notes/seen') return { status: 204 };
    // Signing out leaves the demo; there is no session to end.
    if (path === 'auth/logout') return { status: 200, body: { endSessionUrl: 'leave' } };
    if (path === 'alerting/preferences' && method === 'PUT') {
      kept.set(path, body);
      return { status: 200, body };
    }
    if (path === 'alert-flows/preview') return { status: 200, body: { eventsIn30Days: wouldRun(body as unknown as FlowInput) } };
    if (path.startsWith('alert-flows')) return flow(method, id, body);
    if (path === 'response-targets' && method === 'PUT') {
      const view = { ...body, revision: Number(body.revision) + 1, updatedAt: time };
      kept.set(path, view);
      return { status: 200, body: view };
    }
    if (path.startsWith('security-alerts/') && step === 'acknowledge')
      return alert(id, (a) => {
        Object.assign(a, { state: 'acknowledged', acknowledgedAt: time }, body.takeOwnership ? { ownerId: me.id, ownerName: me.displayName } : {});
        return [{ kind: 'acknowledged', note: null }, ...(body.takeOwnership ? [{ kind: 'owner', note: null }] : [])];
      });
    if (path.startsWith('security-alerts/') && step === 'hand-over') {
      const team = at<TeamList>('teams').items.find((x) => x.id === body.teamId);
      if (!team) return { status: 400 };
      return alert(id, (a) => {
        const count = (teamId: string | null, by: number) => {
          for (const x of at<TeamList>('teams').items)
            if (x.id === teamId)
              Object.assign(x, { openAlerts: x.openAlerts + by, unacknowledged: Math.max(0, x.unacknowledged + (by > 0 || a.state === 'new' ? by : 0)) });
        };
        count(a.teamId, -1);
        count(team.id, 1);
        Object.assign(a, {
          teamId: team.id,
          teamName: team.name,
          state: 'new',
          ownerId: null,
          ownerName: null,
          acknowledgedAt: null,
          revision: a.revision + 1,
          revisedAt: time,
        });
        return [{ kind: 'handed_over', note: String(body.note), teamName: team.name }];
      });
    }
    if (path.startsWith('security-alerts/') && step === 'resolve')
      return alert(id, (a) => {
        const open = at<{ open: Record<string, number> }>('alerting').open;
        open[a.priority] = Math.max(0, (open[a.priority] ?? 0) - 1);
        Object.assign(a, { state: 'resolved', resolvedAt: time, resolvedReason: 'by_person', acknowledgedAt: a.acknowledgedAt ?? time });
        return [{ kind: 'resolved', note: String(body.note) }];
      });
    if (kept.has(`campaigns/${id}`) && path.startsWith('campaigns/')) {
      if (step === 'tasks') return { status: 201, body: addTask(id, body) };
      if (step === 'plans') return plan(id, body as never);
      if (step === 'communications') {
        const contact = { recipientRef: null, ...body, id: newId(), recordedAt: time } as unknown as Communication;
        at<{ items: Communication[] }>(path).items.unshift(contact);
        return { status: 201, body: contact };
      }
    }
    if (path.startsWith('campaign-tasks/') && !step) {
      for (const [address, answer] of kept) {
        const task = /^campaigns\/[0-9a-f-]{36}$/.test(address) ? (answer as CampaignDetail).tasks.find((t) => t.id === id) : undefined;
        if (!task) continue;
        const done = ['done', 'failed', 'cancelled'].includes(String(body.status));
        Object.assign(task, body, { updatedAt: time, completedAt: done ? time : task.completedAt });
        countTasks(task.campaignId);
        return { status: 200, body: task };
      }
    }
    if (path === 'patch-strategies/preview') {
      const first = kept.get(
        nameOf(
          path,
          Object.entries(body).map(([k, v]) => [k, String(v)]),
        ),
      );
      if (first) return { status: 200, body: first };
    }
    if (path.startsWith('plans/') && step === 'approve') return approve(id);
    if (path === 'planner/approve') return approveCompany(body as never);
    return { status: 403, body: { detail: 'Not available in the demo.', code: 'demo' }, refused: 'action' };
  }

  return {
    answer(method: string, address: string, body: unknown = {}): Answer {
      const [path = '', query = ''] = address.split('?', 2);
      if (path === 'auth/csrf') return { status: 200, body: { token: 'demo' } };
      const result =
        method === 'GET' ? read(decodeURIComponent(path), new URLSearchParams(query)) : write(method, decodeURIComponent(path), (body ?? {}) as Item);
      return result.body === undefined ? result : { ...result, body: inLanguage(result.body) };
    },
  };
}
