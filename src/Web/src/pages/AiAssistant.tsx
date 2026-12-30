// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Connecting the AI assistant a company already uses (PSCP-168, docs/111). An administrator decides whether it may read
// Aftory and whether it sees names; then every member connects their own assistant with their own key.
import { useEffect, useState, type FormEvent } from 'react';
import * as tokensApi from '../api/apiTokens';
import type { ApiTokenList } from '../api/apiTokens';
import * as accessApi from '../api/assistantAccess';
import type { AssistantAccess, AssistantMode } from '../api/assistantAccess';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { CopyText } from '../components/CopyText';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { TokenTable, type ApiTokensClient } from './ApiTokens';

export type AiAssistantClient = Pick<typeof accessApi, 'getAssistantAccess' | 'setAssistantAccess'> & ApiTokensClient;

const modes: AssistantMode[] = ['off', 'names_hidden', 'names_shown'];
const programs = ['claudeCode', 'claudeApp', 'other'] as const;
type Program = (typeof programs)[number];

const samples: MessageKey[] = ['assistant.sample.1', 'assistant.sample.2', 'assistant.sample.3', 'assistant.sample.4', 'assistant.sample.5'];

const defaultClient: AiAssistantClient = { ...accessApi, ...tokensApi };

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; access: AssistantAccess; keys: ApiTokenList };

export function AiAssistant({ tenant, client = defaultClient }: { tenant: Membership; client?: AiAssistantClient }) {
  const { t } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [version, setVersion] = useState(0);
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [issued, setIssued] = useState<string | null>(null);
  const refresh = () => setVersion((v) => v + 1);

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([client.getAssistantAccess(tenant.tenantId, controller.signal), client.listApiTokens(tenant.tenantId, false, controller.signal)]).then(
      ([access, keys]) => setLoad({ kind: 'ready', access, keys }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const on = load.kind === 'ready' && load.access.mode !== 'off';
  const mine = load.kind === 'ready' ? load.keys.items.filter((k) => k.scope === 'assistant') : [];

  return (
    <>
      <header className="page-header">
        <h1>{t('assistant.title')}</h1>
        <p className="lead">{t('assistant.lead')}</p>
      </header>

      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('assistant.failed')}
        </p>
      )}

      {load.kind === 'ready' && (
        <>
          <section className="panel" aria-labelledby="assistant-access">
            <h2 id="assistant-access">{t('assistant.access')}</h2>
            {isAdmin ? (
              <Access key={load.access.revision} tenant={tenant} client={client} access={load.access} onSaved={refresh} />
            ) : (
              <p>{t(`assistant.now.${load.access.mode}` as MessageKey)}</p>
            )}
          </section>

          {on && (
            <Connect
              tenant={tenant}
              client={client}
              access={load.access}
              keys={load.keys}
              issued={issued}
              onIssued={(token) => (setIssued(token), refresh())}
            />
          )}

          {mine.length > 0 && (
            <section className="panel" aria-labelledby="assistant-keys">
              <h2 id="assistant-keys">{t('assistant.keys')}</h2>
              <TokenTable tenant={tenant} client={client} items={mine} showOwner={false} onChanged={refresh} />
            </section>
          )}
          {isAdmin && (
            <p className="hint">
              {t('assistant.everyone')} <Link href="/api-tokens">{t('nav.apiTokens')}</Link>
            </p>
          )}

          <section className="panel" aria-labelledby="assistant-samples">
            <h2 id="assistant-samples">{t('assistant.samples')}</h2>
            <ul>
              {samples.map((s) => (
                <li key={s}>{t(s)}</li>
              ))}
            </ul>
            <p className="hint">{t('assistant.limits')}</p>
          </section>
        </>
      )}
    </>
  );
}

function Access({ tenant, client, access, onSaved }: { tenant: Membership; client: AiAssistantClient; access: AssistantAccess; onSaved: () => void }) {
  const { t } = useI18n();
  const [mode, setMode] = useState(access.mode);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<MessageKey | null>(null);

  const save = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client.setAssistantAccess(tenant.tenantId, mode, access.revision).then(onSaved, (err: unknown) => {
      setBusy(false);
      setError(err instanceof ApiError && err.status === 409 ? 'assistant.changed' : 'tokens.actionFailed');
    });
  };

  return (
    <form className="form" onSubmit={save}>
      <fieldset className="roles assistant-modes">
        <legend>{t('assistant.question')}</legend>
        {modes.map((m) => (
          <label key={m} className="check">
            <input type="radio" name="assistant-mode" value={m} checked={mode === m} onChange={() => setMode(m)} />
            <span>
              <strong>{t(`assistant.mode.${m}` as MessageKey)}</strong>
              <span className="hint">{t(`assistant.modeHint.${m}` as MessageKey)}</span>
            </span>
          </label>
        ))}
      </fieldset>
      {mode !== 'off' && <p className="notice">{t('assistant.leaves')}</p>}
      {error && (
        <p className="notice" role="alert">
          {t(error)}
        </p>
      )}
      <button type="submit" className="button-primary" disabled={busy || mode === access.mode}>
        {t('assistant.save')}
      </button>
    </form>
  );
}

function Connect({
  tenant,
  client,
  access,
  keys,
  issued,
  onIssued,
}: {
  tenant: Membership;
  client: AiAssistantClient;
  access: AssistantAccess;
  keys: ApiTokenList;
  issued: string | null;
  onIssued: (token: string) => void;
}) {
  const { t } = useI18n();
  const [program, setProgram] = useState<Program>('claudeCode');
  const [days, setDays] = useState(keys.defaultLifetimeDays);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const full = keys.items.filter((k) => k.active).length >= keys.maxActive;

  const issue = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setFailed(false);
    client.createApiToken(tenant.tenantId, t(`assistant.program.${program}` as MessageKey), days, 'assistant').then(
      (r) => {
        setBusy(false);
        onIssued(r.token);
      },
      () => {
        setBusy(false);
        setFailed(true);
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="assistant-connect">
      <h2 id="assistant-connect">{t('assistant.connect')}</h2>
      <p className="hint">{t('assistant.connectHint')}</p>
      <form className="form" onSubmit={issue}>
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('assistant.program')}</span>
            <select value={program} onChange={(e) => setProgram(e.target.value as Program)}>
              {programs.map((p) => (
                <option key={p} value={p}>
                  {t(`assistant.program.${p}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('tokens.lifetime')}</span>
            <select value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {keys.lifetimeDays.map((d) => (
                <option key={d} value={d}>
                  {t('tokens.days').replace('{n}', String(d))}
                </option>
              ))}
            </select>
          </label>
        </div>
        {failed && (
          <p className="notice" role="alert">
            {t('tokens.actionFailed')}
          </p>
        )}
        {full ? (
          <p className="notice">{t('tokens.limit').replace('{n}', String(keys.maxActive))}</p>
        ) : (
          <button type="submit" className={issued ? 'button-secondary' : 'button-primary'} disabled={busy}>
            {t(issued ? 'assistant.issueAnother' : 'assistant.issue')}
          </button>
        )}
      </form>
      {issued && (
        <div className="issued" role="status">
          <p>{t('assistant.once')}</p>
          <Steps program={program} address={access.address} token={issued} />
        </div>
      )}
      {!access.addressConfirmed && <p className="hint">{t('assistant.addressGuessed').replace('{address}', access.address)}</p>}
    </section>
  );
}

/** What to do in the assistant's own program, with the address and the key already filled in. */
function Steps({ program, address, token }: { program: Program; address: string; token: string }) {
  const { t } = useI18n();
  const value = `Bearer ${token}`;
  if (program === 'claudeApp')
    return (
      <>
        <ol className="assistant-steps">
          <li>{t('assistant.app.1')}</li>
          <li>
            {t('assistant.app.2')} <Value text={address} label={t('assistant.copyAddress')} />
          </li>
          <li>
            {t('assistant.app.3')} <Value text={value} label={t('assistant.copyValue')} />
          </li>
        </ol>
        <p className="hint">{t('assistant.app.reach')}</p>
        <p className="hint">{t('assistant.app.shared')}</p>
      </>
    );

  const text =
    program === 'claudeCode'
      ? `claude mcp add --transport http aftory ${address} --header "Authorization: ${value}"`
      : JSON.stringify(
          {
            mcpServers: {
              aftory: {
                type: 'http',
                url: address,
                headers: { Authorization: value },
              },
            },
          },
          null,
          2,
        );
  return (
    <>
      <p>{t(program === 'claudeCode' ? 'assistant.code.run' : 'assistant.other.paste')}</p>
      <pre className="code-sample" tabIndex={0} role="region" aria-label={t('assistant.sample')}>
        <code>{text}</code>
      </pre>
      <CopyText text={text} label={t('assistant.copy')} />
      <p className="hint">{t(program === 'claudeCode' ? 'assistant.code.then' : 'assistant.other.then')}</p>
    </>
  );
}

const Value = ({ text, label }: { text: string; label: string }) => (
  <>
    <code className="assistant-value">{text}</code> <CopyText text={text} label={label} />
  </>
);
