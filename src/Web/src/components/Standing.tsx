// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Known vulnerabilities at an installation (PSCP-172, docs/113). States and counts come from the server.
import type { Standing, StandingState, StandingTotals } from '../api/fleet';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

export const standingTag: Record<StandingState, string> = {
  affected: 'tag tag--flush tag--affected',
  undecided: 'tag tag--flush tag--review',
  to_assess: 'tag tag--flush tag--info',
  none: 'tag tag--flush tag--verified',
};

const impactOf = (vulnerability: string) => `/vulnerabilities?vulnerabilityId=${encodeURIComponent(vulnerability)}`;

/** Identifiers as links; past the limit only how many more there are. */
function Identifiers({ ids, limit }: { ids: string[]; limit: number }) {
  const { t } = useI18n();
  return (
    <>
      {ids.slice(0, limit).map((id) => (
        <Link key={id} href={impactOf(id)} className="mono block standing__id">
          {id}
        </Link>
      ))}
      {ids.length > limit && <span className="hint block">{t('gaps.andMore').replace('{n}', String(ids.length - limit))}</span>}
    </>
  );
}

/** The state in one cell: the word, and which vulnerabilities it is about. */
export function StandingCell({ standing }: { standing: Standing | null | undefined }) {
  const { t, tn } = useI18n();
  if (!standing) return <>—</>;
  const ids = standing.state === 'affected' ? standing.affected : standing.state === 'undecided' ? standing.undecided : [];
  return (
    <>
      <span className={standingTag[standing.state]}>{t(`standing.${standing.state}`)}</span>
      <Identifiers ids={ids} limit={2} />
      {standing.state === 'to_assess' && <span className="hint block">{tn('standing.waiting', standing.toAssess)}</span>}
    </>
  );
}

/** Everything known about one installation, without asking for an identifier first. */
export function StandingPanel({ standing }: { standing: Standing }) {
  const { t, tn } = useI18n();
  const lists: { key: MessageKey; ids: string[] }[] = [
    { key: 'standing.affectedBy', ids: standing.affected },
    { key: 'standing.undecidedBy', ids: standing.undecided },
  ];
  return (
    <section className="panel" aria-labelledby="standing-title">
      <div className="panel-head">
        <h2 id="standing-title">{t('standing.title')}</h2>
        <span className={standingTag[standing.state]}>{t(`standing.${standing.state}`)}</span>
      </div>
      {lists
        .filter((l) => l.ids.length > 0)
        .map((l) => (
          <div key={l.key}>
            <h3 className="subhead">{t(l.key)}</h3>
            <ul className="standing__list">
              {l.ids.map((id) => (
                <li key={id}>
                  <Link href={impactOf(id)} className="mono">
                    {id}
                  </Link>
                </li>
              ))}
            </ul>
          </div>
        ))}
      {standing.toAssess > 0 && <p>{tn('standing.waitingLong', standing.toAssess)}</p>}
      <p className="hint">{t(standing.state === 'none' ? 'standing.noneHint' : 'standing.hint')}</p>
    </section>
  );
}

/** What the numbers cover, so that "none" is never read as "no vulnerability exists". */
export function StandingNote({ totals }: { totals: StandingTotals }) {
  const { t, tn } = useI18n();
  return (
    <p className="hint">
      {tn('standing.considered', totals.considered)}
      {totals.more > 0 && ` ${t('standing.more').replace('{n}', String(totals.more))}`} {t('standing.noneHint')}
    </p>
  );
}
