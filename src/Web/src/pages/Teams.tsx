// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type CSSProperties, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as identityApi from '../api/identity';
import type { Member, Membership } from '../api/identity';
import * as teamsApi from '../api/teams';
import type { Shift, Team, TeamInput, TeamList } from '../api/teams';
import { ConfirmButton } from '../components/ConfirmButton';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type TeamsClient = Pick<typeof teamsApi, 'listTeams' | 'saveTeam' | 'removeTeam' | 'addSubstitute' | 'removeSubstitute'> &
  Pick<typeof identityApi, 'listMembers'>;

const defaultClient: TeamsClient = { ...teamsApi, listMembers: identityApi.listMembers };
const nameOf = (p: { name: string | null } | undefined) => p?.name ?? '—';
const initials = (name: string) =>
  name
    .split(/\s+/)
    .slice(0, 2)
    .map((w) => w[0]?.toUpperCase())
    .join('');

const blank = (): TeamInput => ({
  name: '',
  description: '',
  leadId: null,
  memberIds: [],
  productIds: [],
  rotation: [],
  shiftDays: 7,
  rotationStart: new Date().toISOString().slice(0, 10),
  handoverTime: '09:00',
  timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC',
});

const toInput = (t: Team): TeamInput => ({
  name: t.name,
  description: t.description ?? '',
  leadId: t.lead?.id ?? null,
  memberIds: t.members.map((m) => m.id),
  productIds: t.products.map((p) => p.id),
  rotation: t.rotation,
  shiftDays: t.shiftDays,
  rotationStart: t.rotationStart,
  handoverTime: t.handoverTime,
  timeZone: t.timeZone,
  revision: t.revision,
});

/**
 * The departments that answer for products, and who is on call in each (PSCP-146, docs/101). Everybody sees whom to call;
 * the administrator keeps the teams, and the members of a team say who stands in.
 */
export function Teams({ tenant, userId, client = defaultClient }: { tenant: Membership; userId: string; client?: TeamsClient }) {
  const { t } = useI18n();
  const canEdit = hasAnyRole(tenant, 'administrator');
  const canRespond = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
  const [list, setList] = useState<TeamList | 'failed' | null>(null);
  const [members, setMembers] = useState<Member[]>([]);
  const [version, setVersion] = useState(0);
  const [editing, setEditing] = useState<{ id: string | null; input: TeamInput } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listTeams(tenant.tenantId, controller.signal).then(setList, () => !controller.signal.aborted && setList('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  useEffect(() => {
    if (!canEdit) return;
    const controller = new AbortController();
    client.listMembers(tenant.tenantId, controller.signal).then(
      (all) => setMembers(all.filter((m) => m.status === 'active')),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, canEdit]);

  const act = (call: () => Promise<unknown>, message: string) => {
    setBusy(true);
    setError(null);
    setSaved(null);
    call().then(
      () => {
        setBusy(false);
        setEditing(null);
        setSaved(message);
        setVersion((v) => v + 1);
      },
      (e: unknown) => {
        setBusy(false);
        const details = e instanceof ApiError && e.errors ? Object.values(e.errors).flat() : e instanceof ApiError && e.detail ? [e.detail] : [];
        setError(details.length > 0 ? `${t('teams.invalid')} ${details.join(' ')}` : t('teams.failed'));
      },
    );
  };

  if (list === null) return <p className="hint">{t('products.loading')}</p>;
  if (list === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );

  // A product another team answers for cannot be chosen twice.
  const free = [...list.productsWithoutTeam, ...(list.items.find((x) => x.id === editing?.id)?.products ?? [])];
  return (
    <>
      <header className="page-header">
        <h1>{t('nav.teams')}</h1>
        <p className="lead">{t('teams.lead')}</p>
        {!editing && canEdit && list.items.length < list.maxTeams && (
          <div className="page-add">
            <button type="button" className="button-primary" onClick={() => setEditing({ id: null, input: blank() })}>
              {t('teams.add')}
            </button>
          </div>
        )}
      </header>
      {saved && (
        <p className="notice" role="status">
          {saved}
        </p>
      )}
      {error && !editing && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {list.items.length === 0 && (
        <section className="panel" aria-labelledby="teams-none">
          <h2 id="teams-none">{t('teams.none')}</h2>
          <p className="hint">{t(canEdit ? 'teams.noneHint' : 'teams.noneAsk')}</p>
        </section>
      )}
      {editing && (
        <TeamForm
          key={editing.id ?? 'new'}
          input={editing.input}
          isNew={editing.id === null}
          members={members}
          products={free}
          busy={busy}
          error={error}
          onCancel={() => {
            setEditing(null);
            setError(null);
          }}
          onSave={(input) => act(() => client.saveTeam(tenant.tenantId, editing.id, input), t('teams.saved').replace('{name}', input.name))}
        />
      )}
      {list.productsWithoutTeam.length > 0 && list.items.length > 0 && (
        <p className="notice">
          {t('teams.unowned')} {list.productsWithoutTeam.map((p) => p.name).join(', ')}.
        </p>
      )}
      {list.items.map((team) => (
        <TeamPanel
          key={team.id}
          team={team}
          busy={busy}
          canStandIn={canEdit || (canRespond && team.members.some((m) => m.id === userId))}
          onEdit={canEdit ? () => setEditing({ id: team.id, input: toInput(team) }) : undefined}
          onRemove={canEdit ? () => act(() => client.removeTeam(tenant.tenantId, team.id), t('teams.removed').replace('{name}', team.name)) : undefined}
          onStandIn={(input) => act(() => client.addSubstitute(tenant.tenantId, team.id, input), t('teams.standInSaved'))}
          onStandInRemoved={(id) => act(() => client.removeSubstitute(tenant.tenantId, team.id, id), t('teams.standInRemoved'))}
        />
      ))}
    </>
  );
}

function TeamPanel({
  team,
  busy,
  canStandIn,
  onEdit,
  onRemove,
  onStandIn,
  onStandInRemoved,
}: {
  team: Team;
  busy: boolean;
  canStandIn: boolean;
  onEdit?: () => void;
  onRemove?: () => void;
  onStandIn: (input: { userId: string; from: string; to: string }) => void;
  onStandInRemoved: (id: string) => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [planning, setPlanning] = useState(false);
  const [now, ...next] = team.shifts;
  const time = (v: string) => formatDateTime(new Date(v));
  return (
    <section className="panel team" aria-labelledby={`team-${team.id}`}>
      <div className="team__head">
        <div>
          <h2 id={`team-${team.id}`}>{team.name}</h2>
          {team.description && <p className="hint">{team.description}</p>}
        </div>
        {team.openAlerts > 0 ? (
          <Link href={`/security-alerts?team=${team.id}`} className={`tag ${team.unacknowledged > 0 ? 'tag--affected' : 'tag--review'}`}>
            {t(team.unacknowledged > 0 ? 'teams.alertsWaiting' : 'teams.alertsOpen')
              .replace('{n}', String(team.unacknowledged > 0 ? team.unacknowledged : team.openAlerts))
              .replace('{all}', String(team.openAlerts))}
          </Link>
        ) : (
          <span className="tag tag--verified">{t('teams.noAlerts')}</span>
        )}
      </div>

      <div className="team__call">
        {now ? (
          <>
            <span className="team__face" aria-hidden="true">
              {initials(nameOf(now.person))}
            </span>
            <p>
              <span className="hint">{t('teams.onCall')}</span>
              <strong>{nameOf(now.person)}</strong>
              <span className="hint">
                {now.to ? t('teams.until').replace('{time}', time(now.to)) : t('teams.always')}
                {now.substitute && ` · ${t('teams.standsIn')}`}
              </span>
            </p>
          </>
        ) : (
          <p className="hint">{t(team.lead ? 'teams.nobodyLead' : 'teams.nobodyAll').replace('{name}', nameOf(team.lead ?? undefined))}</p>
        )}
      </div>

      {now?.to && next.length > 0 && <Turns shifts={team.shifts.slice(0, 5)} />}

      <dl className="facts">
        <div>
          <dt>{t('teams.products')}</dt>
          <dd>
            {team.products.length === 0
              ? t('teams.noProducts')
              : team.products.map((p, i) => (
                  <span key={p.id}>
                    {i > 0 && ', '}
                    <Link href={`/products/${p.id}`}>{p.name}</Link>
                  </span>
                ))}
          </dd>
        </div>
        <div>
          <dt>{t('teams.leader')}</dt>
          <dd>{team.lead ? nameOf(team.lead) : t('teams.noLead')}</dd>
        </div>
        <div>
          <dt>{t('teams.members')}</dt>
          <dd>{team.members.map(nameOf).join(', ')}</dd>
        </div>
        {team.rotation.length > 1 && (
          <div>
            <dt>{t('teams.rhythm')}</dt>
            <dd>{t('teams.rhythmIs').replace('{n}', String(team.shiftDays)).replace('{time}', team.handoverTime).replace('{tz}', team.timeZone)}</dd>
          </div>
        )}
      </dl>

      {team.substitutes.length > 0 && (
        <ul className="team__standins" aria-label={t('teams.standIns')}>
          {team.substitutes.map((s) => (
            <li key={s.id}>
              {t('teams.standInIs').replace('{name}', nameOf(s.person)).replace('{from}', time(s.from)).replace('{to}', time(s.to))}
              {canStandIn && (
                <button type="button" className="button-quiet" disabled={busy} onClick={() => onStandInRemoved(s.id)}>
                  {t('teams.takeBack')}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}

      {planning ? (
        <StandInForm
          team={team}
          busy={busy}
          onCancel={() => setPlanning(false)}
          onSave={(input) => {
            setPlanning(false);
            onStandIn(input);
          }}
        />
      ) : (
        (canStandIn || onEdit) && (
          <div className="actions-row">
            {canStandIn && (
              <button type="button" className="button-secondary" disabled={busy} onClick={() => setPlanning(true)}>
                {t('teams.standIn')}
              </button>
            )}
            {onEdit && (
              <button type="button" className="button-quiet" disabled={busy} onClick={onEdit}>
                {t('teams.edit')}
              </button>
            )}
            {onRemove && (
              <ConfirmButton
                label={t('teams.remove')}
                question={t('teams.removeAsk').replace('{name}', team.name)}
                consequence={team.products.length > 0 ? t('teams.removeProducts').replace('{names}', team.products.map((p) => p.name).join(', ')) : undefined}
                disabled={busy}
                onConfirm={onRemove}
              />
            )}
          </div>
        )
      )}
    </section>
  );
}

/** The turns to come, each as wide as it is long; a stand-in is dashed. */
function Turns({ shifts }: { shifts: Shift[] }) {
  const { t, locale } = useI18n();
  const day = new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'short' });
  return (
    <ol className="team__turns" aria-label={t('teams.turns')}>
      {shifts.map((s, i) => {
        const hours = s.to ? (Date.parse(s.to) - Date.parse(s.from)) / 3_600_000 : 168;
        return (
          <li
            key={s.from}
            className={s.substitute ? 'is-standin' : i === 0 ? 'is-now' : undefined}
            style={{ '--w': Math.max(1, Math.sqrt(hours)) } as CSSProperties}
          >
            <strong>{nameOf(s.person)}</strong>
            <span>
              {day.format(new Date(s.from))}
              {s.to && `–${day.format(new Date(s.to))}`}
              {s.substitute && ` · ${t('teams.standsIn')}`}
            </span>
          </li>
        );
      })}
    </ol>
  );
}

function StandInForm({
  team,
  busy,
  onSave,
  onCancel,
}: {
  team: Team;
  busy: boolean;
  onSave: (input: { userId: string; from: string; to: string }) => void;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [userId, setUserId] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const submit = (e: FormEvent) => {
    e.preventDefault();
    onSave({ userId, from: new Date(from).toISOString(), to: new Date(to).toISOString() });
  };
  return (
    <form className="form-inline" onSubmit={submit}>
      <label className="field">
        <span>{t('teams.whoStandsIn')}</span>
        <select value={userId} onChange={(e) => setUserId(e.target.value)} required>
          <option value="">{t('teams.choose')}</option>
          {team.members.map((m) => (
            <option key={m.id} value={m.id}>
              {nameOf(m)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('teams.from')}</span>
        <input type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} required />
      </label>
      <label className="field">
        <span>{t('teams.to')}</span>
        <input type="datetime-local" value={to} min={from} onChange={(e) => setTo(e.target.value)} required />
      </label>
      <button type="submit" className="button-primary" disabled={busy || !userId || !from || !to || to <= from}>
        {t('teams.standInSave')}
      </button>
      <button type="button" className="button-quiet" onClick={onCancel}>
        {t('monitoring.cancel')}
      </button>
    </form>
  );
}

function TeamForm({
  input: initial,
  isNew,
  members,
  products,
  busy,
  error,
  onSave,
  onCancel,
}: {
  input: TeamInput;
  isNew: boolean;
  members: Member[];
  products: { id: string; name: string }[];
  busy: boolean;
  error: string | null;
  onSave: (input: TeamInput) => void;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [input, setInput] = useState(initial);
  const set = (change: Partial<TeamInput>) => setInput({ ...input, ...change });
  const flip = (list: string[], id: string) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
  const name = (id: string) => {
    const m = members.find((x) => x.userId === id);
    return m?.displayName ?? m?.email ?? '—';
  };
  const move = (i: number, by: number) => {
    const next = [...input.rotation];
    const [moved] = next.splice(i, 1);
    if (moved) next.splice(i + by, 0, moved);
    set({ rotation: next });
  };
  return (
    <section className="panel" aria-labelledby="team-form">
      <h2 id="team-form">{t(isNew ? 'teams.add' : 'teams.edit')}</h2>
      <form
        className="form"
        onSubmit={(e) => {
          e.preventDefault();
          onSave(input);
        }}
      >
        <label className="field">
          <span>{t('teams.name')}</span>
          <input value={input.name} maxLength={100} placeholder={t('teams.nameHint')} onChange={(e) => set({ name: e.target.value })} required />
        </label>
        <label className="field">
          <span>{t('teams.description')}</span>
          <input value={input.description} maxLength={500} onChange={(e) => set({ description: e.target.value })} />
        </label>
        <fieldset className="roles">
          <legend>{t('teams.members')}</legend>
          {members.map((m) => (
            <label key={m.userId} className="check">
              <input
                type="checkbox"
                checked={input.memberIds.includes(m.userId)}
                onChange={() => {
                  const memberIds = flip(input.memberIds, m.userId);
                  set({
                    memberIds,
                    // A new member joins the rotation at its end; one taken out leaves it.
                    rotation: memberIds.includes(m.userId) ? [...input.rotation, m.userId] : input.rotation.filter((x) => x !== m.userId),
                    leadId: input.leadId && memberIds.includes(input.leadId) ? input.leadId : null,
                  });
                }}
              />
              {name(m.userId)}
            </label>
          ))}
        </fieldset>
        <label className="field field--narrow">
          <span>{t('teams.leader')}</span>
          <select value={input.leadId ?? ''} onChange={(e) => set({ leadId: e.target.value || null })}>
            <option value="">{t('teams.noLead')}</option>
            {input.memberIds.map((id) => (
              <option key={id} value={id}>
                {name(id)}
              </option>
            ))}
          </select>
        </label>
        <fieldset className="roles">
          <legend>{t('teams.products')}</legend>
          <p className="hint">{t('teams.productsHint')}</p>
          {products.map((p) => (
            <label key={p.id} className="check">
              <input type="checkbox" checked={input.productIds.includes(p.id)} onChange={() => set({ productIds: flip(input.productIds, p.id) })} />
              {p.name}
            </label>
          ))}
          {products.length === 0 && <p className="hint">{t('teams.noFree')}</p>}
        </fieldset>
        <fieldset className="roles">
          <legend>{t('teams.rotation')}</legend>
          <p className="hint">{t('teams.rotationHint')}</p>
          <ol className="team__order">
            {input.rotation.map((id, i) => (
              <li key={id}>
                <span>{name(id)}</span>
                <button
                  type="button"
                  className="button-quiet"
                  disabled={i === 0}
                  aria-label={t('teams.earlier').replace('{name}', name(id))}
                  onClick={() => move(i, -1)}
                >
                  ↑
                </button>
                <button
                  type="button"
                  className="button-quiet"
                  disabled={i === input.rotation.length - 1}
                  aria-label={t('teams.later').replace('{name}', name(id))}
                  onClick={() => move(i, 1)}
                >
                  ↓
                </button>
                <button
                  type="button"
                  className="button-quiet"
                  aria-label={t('teams.outOfTurnsName').replace('{name}', name(id))}
                  onClick={() => set({ rotation: input.rotation.filter((x) => x !== id) })}
                >
                  {t('teams.outOfTurns')}
                </button>
              </li>
            ))}
          </ol>
          {input.memberIds
            .filter((id) => !input.rotation.includes(id))
            .map((id) => (
              <button key={id} type="button" className="button-quiet" onClick={() => set({ rotation: [...input.rotation, id] })}>
                {t('teams.intoTurns').replace('{name}', name(id))}
              </button>
            ))}
          <div className="form-inline">
            <label className="field field--narrow">
              <span>{t('teams.shiftDays')}</span>
              <input type="number" min={1} max={28} value={input.shiftDays} onChange={(e) => set({ shiftDays: Number(e.target.value) || 1 })} />
            </label>
            <label className="field field--narrow">
              <span>{t('teams.handoverTime')}</span>
              <input type="time" value={input.handoverTime} onChange={(e) => set({ handoverTime: e.target.value })} required />
            </label>
            <label className="field field--narrow">
              <span>{t('teams.rotationStart')}</span>
              <input type="date" value={input.rotationStart} onChange={(e) => set({ rotationStart: e.target.value })} required />
            </label>
            <label className="field field--narrow">
              <span>{t('rules.timeZone')}</span>
              <input value={input.timeZone} onChange={(e) => set({ timeZone: e.target.value })} required />
            </label>
          </div>
        </fieldset>
        <div className="actions-row">
          <button type="submit" className="button-primary" disabled={busy || input.name.trim() === '' || input.memberIds.length === 0}>
            {t('teams.save')}
          </button>
          <button type="button" className="button-quiet" onClick={onCancel}>
            {t('monitoring.cancel')}
          </button>
        </div>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
      </form>
    </section>
  );
}
