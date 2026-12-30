// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Whom an alert rule, a step of its escalation or a flow tells: teams, roles and single people (docs/101 §3).
import { teamReaches, type AlertAudience, type TeamReach } from '../api/alerts';
import type { Member, Role } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

const roleNames: Role[] = ['administrator', 'security-manager', 'operator', 'viewer'];

export interface AudienceContext {
  members: Member[];
  teams: { id: string; name: string }[];
}

function memberName(members: Member[], id: string) {
  const m = members.find((x) => x.userId === id);
  return m?.displayName ?? m?.email ?? '—';
}

/** Whom a rule or a step tells, in words. */
export function audienceText(to: AlertAudience, context: AudienceContext, t: (key: MessageKey) => string) {
  const teams = [...(to.responsibleTeam ? [t('rules.responsibleTeam')] : []), ...to.teamIds.map((id) => context.teams.find((x) => x.id === id)?.name ?? '—')];
  return [
    ...teams.map((name) => `${name} (${t(`rules.reach.${to.reach}`)})`),
    ...to.roles.map((x) => t(`role.${x}` as MessageKey)),
    ...to.userIds.map((id) => memberName(context.members, id)),
  ].join(', ');
}

/** Teams first, then roles and single people: a team knows who is on call tonight, a list of names does not. */
export function AudienceFields<T extends AlertAudience>({ value, context, onChange }: { value: T; context: AudienceContext; onChange: (value: T) => void }) {
  const { t } = useI18n();
  const flip = (list: string[], id: string) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
  return (
    <>
      {context.teams.length > 0 && (
        <fieldset className="roles roles--group">
          <legend>{t('audience.teams')}</legend>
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
        </fieldset>
      )}
      <fieldset className="roles roles--group">
        <legend>{t('audience.roles')}</legend>
        {roleNames.map((x) => (
          <label key={x} className="check">
            <input type="checkbox" checked={value.roles.includes(x)} onChange={() => onChange({ ...value, roles: flip(value.roles, x) })} />
            {t(`role.${x}` as MessageKey)}
          </label>
        ))}
      </fieldset>
      {context.members.length > 0 && (
        <fieldset className="roles roles--group">
          <legend>{t('audience.people')}</legend>
          {context.members.map((m) => (
            <label key={m.userId} className="check">
              <input
                type="checkbox"
                checked={value.userIds.includes(m.userId)}
                onChange={() => onChange({ ...value, userIds: flip(value.userIds, m.userId) })}
              />
              {m.displayName ?? m.email ?? m.userId}
            </label>
          ))}
        </fieldset>
      )}
    </>
  );
}
