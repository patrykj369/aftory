// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import type { Membership } from '../api/identity';
import type * as baseApi from '../api/installedBase';
import type { DeclaredVersion, InstalledNode, VersionInput } from '../api/installedBase';
import type * as productsApi from '../api/products';
import type { Release } from '../api/products';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

export type ReleasesClient = Pick<typeof productsApi, 'listReleases'>;

/** What stands in the form: a release, words of the person's own ("other"), or nothing. */
export interface VersionDraft {
  choice: string;
  words: string;
  installedOn: string;
}

const other = 'other';
export const noVersion: VersionDraft = { choice: '', words: '', installedOn: '' };

const draftOf = (d: DeclaredVersion | undefined): VersionDraft =>
  d ? { choice: d.release?.id ?? other, words: d.version ?? '', installedOn: d.installedOn ?? '' } : noVersion;

/** The draft as the API takes it; null when it names no version. */
export function versionInput(draft: VersionDraft): VersionInput | null {
  const version = draft.choice === other ? draft.words.trim() : '';
  if (draft.choice === '' || (draft.choice === other && version === '')) return null;
  return { ...(version ? { version } : { releaseId: draft.choice }), ...(draft.installedOn ? { installedOn: draft.installedOn } : {}) };
}

/** Every release of a product, newest first; null while loading, empty when it has none or they cannot be read. */
export function useReleases(client: ReleasesClient, tenantId: string, productId: string): Release[] | null {
  const [releases, setReleases] = useState<Release[] | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    const load = async () => {
      const items: Release[] = [];
      let cursor: string | null = null;
      do {
        const page: Awaited<ReturnType<typeof client.listReleases>> = await client.listReleases(tenantId, productId, cursor, controller.signal);
        items.push(...page.items);
        cursor = page.page.nextCursor;
      } while (cursor);
      return items;
    };
    load().then(setReleases, () => !controller.signal.aborted && setReleases([]));
    return () => controller.abort();
  }, [client, tenantId, productId]);
  return releases;
}

const today = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

/** Picks a registered release or takes the version in words, because old installations often have no release in Aftory. */
export function VersionFields({ releases, value, onChange }: { releases: Release[] | null; value: VersionDraft; onChange: (value: VersionDraft) => void }) {
  const { t } = useI18n();
  return (
    <div className="version-fields">
      <label className="field">
        <span>{t('declared.field')}</span>
        <select value={value.choice} onChange={(e) => onChange({ ...value, choice: e.target.value })} disabled={releases === null}>
          <option value="">{t('declared.unknown')}</option>
          {releases?.map((r) => (
            <option key={r.id} value={r.id}>
              {`${r.versionLabel} (${r.releaseExternalId})`}
            </option>
          ))}
          <option value={other}>{t('declared.other')}</option>
        </select>
      </label>
      {value.choice === other && (
        <label className="field">
          <span>{t('declared.words')}</span>
          <input
            value={value.words}
            onChange={(e) => onChange({ ...value, words: e.target.value })}
            maxLength={100}
            placeholder={t('declared.wordsExample')}
            autoComplete="off"
            required
          />
        </label>
      )}
      {value.choice !== '' && (
        <label className="field">
          <span>{t('declared.installedOn')}</span>
          <input type="date" value={value.installedOn} max={today()} onChange={(e) => onChange({ ...value, installedOn: e.target.value })} />
        </label>
      )}
    </div>
  );
}

const shown = 3;

/** The version a person gave, always marked as such; the comparison and the vulnerabilities come from the server. */
export function DeclaredVersionNote({ declared }: { declared: DeclaredVersion }) {
  const { t, formatDate } = useI18n();
  const measured = declared.comparison === 'same' || declared.comparison === 'different';
  return (
    <div className="declared-version">
      <span className="observation__sub">
        {t('declared.label')}{' '}
        <span className="mono">{declared.release ? `${declared.release.externalId} · ${declared.release.versionLabel}` : declared.version}</span>
      </span>
      <span className="observation__sub hint">
        {t(`declared.comparison.${declared.comparison}` as MessageKey)}
        {/* Noon keeps the day the same in every time zone. */}
        {declared.installedOn && ` ${t('declared.since').replace('{date}', formatDate(new Date(`${declared.installedOn}T12:00:00`)))}`}
      </span>
      {/* A measurement decides about the server, so the hint is only for a server without one. */}
      {!measured && declared.affectedBy.length > 0 && (
        <span className="observation__sub">
          <span className="tag tag--review">{t('declared.maybeAffected')}</span>{' '}
          {declared.affectedBy.slice(0, shown).map((id, n) => (
            <span key={id}>
              {n > 0 && ', '}
              <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(id)}`} className="mono">
                {id}
              </Link>
            </span>
          ))}
          {declared.affectedBy.length > shown && ` ${t('declared.more').replace('{n}', String(declared.affectedBy.length - shown))}`}
        </span>
      )}
    </div>
  );
}

export function DeclareVersionForm({
  tenant,
  productId,
  node,
  declared,
  client,
  onDone,
}: {
  tenant: Membership;
  productId: string;
  node: InstalledNode;
  declared: DeclaredVersion | undefined;
  client: Pick<typeof baseApi, 'declareVersion'> & ReleasesClient;
  onDone: (changed: boolean) => void;
}) {
  const { t } = useI18n();
  const releases = useReleases(client, tenant.tenantId, productId);
  const [draft, setDraft] = useState(() => draftOf(declared));
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setFailed(false);
    setBusy(true);
    try {
      await client.declareVersion(tenant.tenantId, node.id, versionInput(draft) ?? {});
      onDone(true);
    } catch {
      setFailed(true);
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      <p className="hint">{t('declared.lead')}</p>
      <VersionFields releases={releases} value={draft} onChange={setDraft} />
      {failed && (
        <p className="notice" role="alert">
          {t('products.actionFailed')}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || releases === null || (!declared && versionInput(draft) === null)}>
          {t('base.save')}
        </button>
        <button type="button" className="button-quiet" onClick={() => onDone(false)}>
          {t('members.cancel')}
        </button>
      </div>
    </form>
  );
}
