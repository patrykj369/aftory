// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import {
  environments,
  nodeTypes,
  type Customer,
  type Environment,
  type Installation,
  type InstalledNode,
  type NodeType,
  type TopologySource,
} from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { noVersion, useReleases, versionInput, VersionFields, type ReleasesClient, type VersionDraft } from '../components/DeclaredVersion';
import { IdentifierField } from '../components/IdentifierField';
import { identifierFrom, identifierPattern, installationIdentifier } from '../components/identifier';
import { SearchField } from '../components/ListTools';
import { MissingData } from '../components/MissingData';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useSearchParam } from '../router';
import { canEditOrganisation, canEditRegistry } from './Products';

export type AddInstallationClient = Pick<
  typeof baseApi,
  | 'listCustomers'
  | 'getCustomer'
  | 'createCustomer'
  | 'listInstallations'
  | 'getInstallation'
  | 'createInstallation'
  | 'listNodes'
  | 'createNode'
  | 'declareVersion'
  | 'recordTopology'
> &
  Pick<typeof productsApi, 'listProducts'> &
  ReleasesClient;

const defaultClient: AddInstallationClient = {
  ...baseApi,
  listProducts: productsApi.listProducts,
  listReleases: productsApi.listReleases,
};

const steps = ['customer', 'installation', 'servers'] as const;
type StepKey = (typeof steps)[number];
const address = '/installations/new';

/**
 * Adds a customer, an installation and its servers by hand, one after another (PSCP-162, docs/21). Every step is saved on its
 * own and the address says how far the person got, so it can be left at any point and finished when more is known.
 */
export function AddInstallation({ tenant, client = defaultClient }: { tenant: Membership; client?: AddInstallationClient }) {
  const { t } = useI18n();
  const customerId = useSearchParam('customerId');
  const installationId = useSearchParam('installationId');
  const [customer, setCustomer] = useState<Customer | null>(null);
  const [installation, setInstallation] = useState<Installation | null>(null);
  const [finished, setFinished] = useState<string | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const wanted = installationId ?? customerId;

  useEffect(() => {
    if (!wanted) return;
    const controller = new AbortController();
    const asked = installationId
      ? client.getInstallation(tenant.tenantId, wanted, controller.signal).then(setInstallation)
      : client.getCustomer(tenant.tenantId, wanted, controller.signal).then(setCustomer);
    asked.catch(() => !controller.signal.aborted && setFailed(wanted));
    return () => controller.abort();
  }, [client, tenant.tenantId, wanted, installationId]);

  const step: StepKey = installationId ? 'servers' : customerId ? 'installation' : 'customer';
  const base = installation?.id === installationId ? installation : null;
  const chosen = customer?.id === customerId ? customer : null;
  const done = base !== null && finished === base.id;

  if (!canEditRegistry(tenant)) {
    return (
      <>
        <header className="page-header">
          <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
            <Link href="/installations">{t('base.title')}</Link>
          </nav>
          <h1>{t('base.addInstallation')}</h1>
        </header>
        <p className="notice">{t('add.noRole')}</p>
      </>
    );
  }

  const saved: Partial<Record<StepKey, ReactNode>> = {
    customer: base ? (
      <Link href={`/customers/${base.customerId}`}>{base.customerName}</Link>
    ) : (
      chosen && (
        <>
          <Link href={`/customers/${chosen.id}`}>{chosen.name}</Link> · <Link href={address}>{t('add.otherCustomer')}</Link>
        </>
      )
    ),
    installation: base && (
      <>
        <Link href={`/installations/${base.id}`} className="mono">
          {base.externalId}
        </Link>{' '}
        · {base.productName} · {t(`environment.${base.environment}` as MessageKey)}
      </>
    ),
    servers: base && base.nodesInScope > 0 && t('add.serversSaved').replace('{n}', String(base.nodesInScope)),
  };

  const stateOf = (key: StepKey): StepState => (done || steps.indexOf(key) < steps.indexOf(step) ? 'done' : key === step ? 'current' : 'next');
  const lost = wanted !== null && failed === wanted && (
    <p className="notice" role="alert">
      {t('product.failed')} <Link href={address}>{t('add.startOver')}</Link>
    </p>
  );

  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/installations">{t('base.title')}</Link>
        </nav>
        <h1>{t('base.addInstallation')}</h1>
        <p className="lead">{t('add.lead')}</p>
        {canEditOrganisation(tenant) && (
          <p className="hint">
            {t('add.many')} <Link href="/installations/import">{t('add.importInstead')}</Link>
          </p>
        )}
      </header>

      <Section step="customer" id="add-customer-title" state={stateOf('customer')} saved={saved.customer}>
        {lost || <CustomerStep tenant={tenant} client={client} />}
      </Section>
      <Section step="installation" id="add-installation-title" state={stateOf('installation')} saved={saved.installation}>
        {lost || (chosen && <InstallationStep key={chosen.id} tenant={tenant} client={client} customer={chosen} />)}
      </Section>
      <Section step="servers" id="add-servers-title" state={stateOf('servers')} saved={done && saved.servers} left={done && base.nodesInScope === 0}>
        {lost ||
          (base && (
            <ServersStep
              key={base.id}
              tenant={tenant}
              client={client}
              installation={base}
              onDone={(now) => {
                setInstallation(now);
                setFinished(now.id);
              }}
            />
          ))}
      </Section>

      {done && <Finish installation={base} />}
    </>
  );
}

type StepState = 'done' | 'current' | 'next';

function Section({
  step,
  id,
  state,
  saved,
  left = false,
  children,
}: {
  step: StepKey;
  id: string;
  state: StepState;
  saved?: ReactNode;
  /** Passed over: the person will come back to it. */ left?: boolean;
  children: ReactNode;
}) {
  const { t } = useI18n();
  const heading = useRef<HTMLHeadingElement>(null);
  const before = useRef(state);
  // The next step takes the focus, so a keyboard or a screen reader goes on where the work goes on.
  useEffect(() => {
    if (state === 'current' && before.current !== 'current') heading.current?.focus();
    before.current = state;
  }, [state]);
  return (
    <section className={`panel add-step add-step--${state}`} aria-labelledby={id} aria-current={state === 'current' ? 'step' : undefined}>
      <div>
        <p className="hint">
          {t('add.step')
            .replace('{n}', String(steps.indexOf(step) + 1))
            .replace('{all}', String(steps.length))}
        </p>
        <div className="panel-head">
          <h2 id={id} ref={heading} tabIndex={-1}>
            {t(`add.${step}` as MessageKey)}
          </h2>
          {state === 'done' && <span className={left ? 'status status-review' : 'status status-ok'}>{t(left ? 'add.leftForLater' : 'steps.done')}</span>}
        </div>
        {state !== 'done' && <p className="hint">{t(`add.${step}Lead` as MessageKey)}</p>}
      </div>
      {state === 'done' && saved && <p>{saved}</p>}
      {state === 'current' && children}
    </section>
  );
}

const shownCustomers = 8;

function CustomerStep({ tenant, client }: { tenant: Membership; client: AddInstallationClient }) {
  const { t } = useI18n();
  // A customer belongs to no single product, so a person limited to chosen ones picks from those they see (docs/104).
  const mayAdd = canEditOrganisation(tenant);
  const [mode, setMode] = useState<'list' | 'new' | null>(mayAdd ? null : 'list');
  const [q, setQ] = useState('');
  const [found, setFound] = useState<{ items: Customer[]; total: number } | 'failed' | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listCustomers(tenant.tenantId, false, null, controller.signal, q).then(
      (p) => {
        setFound({ items: p.items, total: p.page.total });
        // Nobody to choose from yet: the form for a new customer comes first.
        setMode((now) => now ?? (p.items.length > 0 ? 'list' : 'new'));
      },
      () => {
        if (controller.signal.aborted) return;
        setFound('failed');
        setMode((now) => now ?? 'new');
      },
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, q]);

  if (mode === null) return <p className="hint">{t('products.loading')}</p>;
  return (
    <>
      {mayAdd && (
        <div className="segmented" role="group" aria-label={t('add.customer')}>
          {(['list', 'new'] as const).map((m) => (
            <button key={m} type="button" className="segmented__option" aria-pressed={mode === m} onClick={() => setMode(m)}>
              {t(`add.customer.${m}`)}
            </button>
          ))}
        </div>
      )}
      {mode === 'new' && <NewCustomer tenant={tenant} client={client} />}
      {mode === 'list' && (
        <>
          <SearchField label={t('customers.search')} value={q} onChange={setQ} />
          {found === 'failed' && (
            <p className="notice" role="alert">
              {t('product.failed')}
            </p>
          )}
          {found !== null && found !== 'failed' && (
            <>
              {found.items.length === 0 && <p className="hint">{t(q ? 'list.none' : 'base.noCustomers')}</p>}
              <ul className="pick-list">
                {found.items.slice(0, shownCustomers).map((c) => (
                  <li key={c.id}>
                    <button type="button" className="pick-list__item" onClick={() => navigate(`${address}?customerId=${c.id}`)}>
                      <span>{c.name}</span>
                      <span className="hint mono">{c.externalId}</span>
                    </button>
                  </li>
                ))}
              </ul>
              {found.total > shownCustomers && (
                <p className="hint">{t('add.customersShown').replace('{shown}', String(shownCustomers)).replace('{all}', String(found.total))}</p>
              )}
            </>
          )}
        </>
      )}
    </>
  );
}

function NewCustomer({ tenant, client }: { tenant: Membership; client: AddInstallationClient }) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [typed, setTyped] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const made = await client.createCustomer(tenant.tenantId, {
        name: name.trim(),
        externalId: (typed ?? identifierFrom(name)).trim(),
      });
      navigate(`${address}?customerId=${made.id}`);
    } catch (err) {
      const status = err instanceof ApiError ? err.status : 0;
      setError(t(status === 409 ? 'add.duplicateCustomer' : status === 400 ? 'products.invalid' : 'products.actionFailed'));
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('base.customerName')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} autoComplete="off" required />
        </label>
        <IdentifierField label={t('products.externalId')} suggested={identifierFrom(name)} typed={typed} onChange={setTyped} />
      </div>
      <Problem text={error} />
      <div>
        <button type="submit" className="button-primary" disabled={busy}>
          {t('add.saveAndGoOn')}
        </button>
      </div>
    </form>
  );
}

const Problem = ({ text }: { text: string | null }) =>
  text && (
    <p className="notice" role="alert">
      {text}
    </p>
  );

/** Every active product: a choice that silently misses some would send people looking for a mistake. */
async function allProducts(client: AddInstallationClient, tenantId: string, signal: AbortSignal): Promise<Product[]> {
  const items: Product[] = [];
  let cursor: string | null = null;
  do {
    const page: Awaited<ReturnType<typeof client.listProducts>> = await client.listProducts(tenantId, false, cursor, signal);
    items.push(...page.items);
    cursor = page.page.nextCursor;
  } while (cursor);
  return items;
}

function InstallationStep({ tenant, client, customer }: { tenant: Membership; client: AddInstallationClient; customer: Customer }) {
  const { t } = useI18n();
  const [products, setProducts] = useState<Product[] | 'failed' | null>(null);
  const [taken, setTaken] = useState<string[]>([]);
  const [picked, setPicked] = useState<string | null>(null);
  const [environment, setEnvironment] = useState<Environment>('production');
  const [typed, setTyped] = useState<string | null>(null);
  const [owner, setOwner] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    allProducts(client, tenant.tenantId, controller.signal).then(setProducts, () => !controller.signal.aborted && setProducts('failed'));
    client.listInstallations(tenant.tenantId, { customerId: customer.id, includeDecommissioned: true }, null, controller.signal).then(
      (p) => setTaken(p.items.map((i) => i.externalId)),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, customer.id]);

  if (products === null) return <p className="hint">{t('products.loading')}</p>;
  if (products === 'failed') return <Problem text={t('product.failed')} />;
  if (products.length === 0)
    return (
      <p className="hint">
        {t('base.needProduct')} <Link href="/products">{t('products.title')}</Link>
      </p>
    );

  const only = products.length === 1 ? products[0] : undefined;
  const product = products.find((p) => p.id === picked) ?? only;
  const suggested = product ? installationIdentifier(customer.externalId, product.externalId, environment, taken) : '';

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!product) return;
    setError(null);
    setBusy(true);
    try {
      const made = await client.createInstallation(tenant.tenantId, {
        externalId: (typed ?? suggested).trim(),
        customerId: customer.id,
        productId: product.id,
        environment,
        processOwnerRef: owner.trim() || undefined,
      });
      navigate(`${address}?installationId=${made.id}`);
    } catch (err) {
      if (err instanceof ApiError && err.code === 'license_limit') setError(t('base.licenseLimit'));
      else if (err instanceof ApiError && err.status === 409 && err.said.includes('identifier')) setError(t('base.duplicateInstallation'));
      else if (err instanceof ApiError && err.status === 409) setError(t('base.archivedParent'));
      else if (err instanceof ApiError && err.status === 400) setError(t('add.invalidIdentifier'));
      else setError(t('products.actionFailed'));
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('base.product')}</span>
          <select value={product?.id ?? ''} onChange={(e) => setPicked(e.target.value)} required>
            {!only && <option value="">{t('base.chooseProduct')}</option>}
            {products.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
        <EnvironmentField value={environment} onChange={setEnvironment} />
      </div>
      <div className="form-row form-row--even">
        <IdentifierField label={t('base.installationId')} suggested={suggested} typed={typed} onChange={setTyped} />
        <OwnerField value={owner} onChange={setOwner} />
      </div>
      <Problem text={error} />
      <div>
        <button type="submit" className="button-primary" disabled={busy}>
          {t('add.saveAndGoOn')}
        </button>
      </div>
    </form>
  );
}

export function EnvironmentField({ value, onChange }: { value: Environment; onChange: (value: Environment) => void }) {
  const { t } = useI18n();
  return (
    <label className="field">
      <span>{t('base.environment')}</span>
      <select value={value} onChange={(e) => onChange(e.target.value as Environment)}>
        {environments.map((env) => (
          <option key={env} value={env}>
            {t(`environment.${env}` as MessageKey)}
          </option>
        ))}
      </select>
    </label>
  );
}

export function OwnerField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const { t } = useI18n();
  return (
    <label className="field">
      <span>{`${t('base.processOwner')} ${t('add.optional')}`}</span>
      <input value={value} onChange={(e) => onChange(e.target.value)} maxLength={128} placeholder={t('base.processOwnerExample')} />
    </label>
  );
}

interface Row {
  key: number;
  externalId: string;
  nodeType: NodeType;
  role: string;
  version: VersionDraft;
}

function ServersStep({
  tenant,
  client,
  installation,
  onDone,
}: {
  tenant: Membership;
  client: AddInstallationClient;
  installation: Installation;
  onDone: (now: Installation) => void;
}) {
  const { t } = useI18n();
  const nextKey = useRef(1);
  const row = (): Row => ({
    key: nextKey.current++,
    externalId: '',
    nodeType: 'server',
    role: '',
    version: noVersion,
  });
  const [rows, setRows] = useState<Row[]>([
    {
      key: 0,
      externalId: '',
      nodeType: 'server',
      role: '',
      version: noVersion,
    },
  ]);
  const releases = useReleases(client, tenant.tenantId, installation.productId);
  const [known, setKnown] = useState<InstalledNode[] | 'failed' | null>(null);
  const [whole, setWhole] = useState(false);
  const [source, setSource] = useState<TopologySource>('customer-confirmation');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    allNodes(client, tenant.tenantId, installation.id, controller.signal).then(setKnown, () => !controller.signal.aborted && setKnown('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, installation.id]);

  const change = (key: number, part: Partial<Row>) => setRows((now) => now.map((r) => (r.key === key ? { ...r, ...part } : r)));
  const active = Array.isArray(known) ? known.filter((n) => n.inScope) : [];
  const filled = rows.filter((r) => r.externalId.trim() !== '');

  const finish = async () => onDone(await client.getInstallation(tenant.tenantId, installation.id));

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    let now = active;
    let at = '';
    let unversioned = '';
    try {
      for (const r of filled) {
        at = r.externalId.trim();
        const made = await client.createNode(tenant.tenantId, installation.id, {
          externalId: at,
          nodeType: r.nodeType,
          role: r.role.trim() || undefined,
        });
        now = [...now, made];
        // What is saved leaves the form at once, so trying again after a mistake sends only the rest.
        setKnown((k) => [...(Array.isArray(k) ? k : []), made]);
        setRows((all) => all.filter((x) => x.key !== r.key));
        const version = versionInput(r.version);
        if (version) {
          unversioned = at;
          await client.declareVersion(tenant.tenantId, made.id, version);
          unversioned = '';
        }
      }
      at = '';
      if (whole && now.length > 0)
        await client.recordTopology(tenant.tenantId, installation.id, {
          nodeExternalIds: now.map((n) => n.externalId),
          confirmedAt: new Date().toISOString(),
          source,
        });
      await finish();
    } catch (err) {
      const status = err instanceof ApiError ? err.status : 0;
      setError(
        unversioned
          ? t('declared.notSaved').replace('{server}', unversioned)
          : at && (status === 409 || status === 400)
            ? `${at}: ${t(status === 409 ? 'base.duplicateNode' : 'add.invalidIdentifier')}`
            : t('products.actionFailed'),
      );
      setBusy(false);
    }
  };

  const skip = async () => {
    setBusy(true);
    try {
      await finish();
    } catch {
      setError(t('products.actionFailed'));
      setBusy(false);
    }
  };

  if (known === null) return <p className="hint">{t('products.loading')}</p>;
  if (known === 'failed') return <Problem text={t('product.failed')} />;
  return (
    <form className="form" onSubmit={(e) => void submit(e)}>
      {active.length > 0 && (
        <p>
          <span className="hint">{t('add.serversKnown')}:</span> <span className="mono">{active.map((n) => n.externalId).join(', ')}</span>
        </p>
      )}
      {rows.map((r, n) => (
        <fieldset key={r.key} className="server-row">
          <legend className="visually-hidden">{t('add.serverN').replace('{n}', String(n + 1))}</legend>
          <label className="field">
            <span>{t('add.serverName')}</span>
            <input
              className="mono"
              value={r.externalId}
              onChange={(e) => change(r.key, { externalId: e.target.value })}
              maxLength={128}
              pattern={identifierPattern}
              title={t('products.externalIdHint')}
              placeholder={t('add.serverExample')}
              autoComplete="off"
              spellCheck={false}
            />
          </label>
          <label className="field">
            <span>{t('base.nodeType')}</span>
            <select value={r.nodeType} onChange={(e) => change(r.key, { nodeType: e.target.value as NodeType })}>
              {nodeTypes.map((type) => (
                <option key={type} value={type}>
                  {t(`nodeType.${type}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('add.serverRole')}</span>
            <input value={r.role} onChange={(e) => change(r.key, { role: e.target.value })} maxLength={64} placeholder={t('base.roleExample')} />
          </label>
          <VersionFields releases={releases} value={r.version} onChange={(version) => change(r.key, { version })} />
          {rows.length > 1 && (
            <button type="button" className="button-quiet" onClick={() => setRows((now) => now.filter((x) => x.key !== r.key))}>
              {t('add.removeRow')}
              <span className="visually-hidden"> {r.externalId || n + 1}</span>
            </button>
          )}
        </fieldset>
      ))}
      <div>
        <button type="button" className="button-secondary" onClick={() => setRows((now) => [...now, row()])}>
          {t('add.nextServer')}
        </button>
      </div>
      {active.length + filled.length > 0 && (
        <div className="server-whole">
          <label className="check">
            <input type="checkbox" checked={whole} onChange={(e) => setWhole(e.target.checked)} />
            {t('add.whole')}
          </label>
          <p className="hint">{t('add.wholeLead')}</p>
          {whole && (
            <label className="field field--short">
              <span>{t('add.wholeSource')}</span>
              <select value={source} onChange={(e) => setSource(e.target.value as TopologySource)}>
                {(['customer-confirmation', 'operator-inventory'] as const).map((s) => (
                  <option key={s} value={s}>
                    {t(`source.${s}`)}
                  </option>
                ))}
              </select>
            </label>
          )}
        </div>
      )}
      <Problem text={error} />
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || (filled.length === 0 && !(whole && active.length > 0))}>
          {t('add.finish')}
        </button>
        {/* A typed name must not be lost: it is saved or cleared before the person leaves. */}
        {filled.length === 0 && (
          <button type="button" className="button-secondary" disabled={busy} onClick={() => void skip()}>
            {t('add.later')}
          </button>
        )}
      </div>
    </form>
  );
}

async function allNodes(client: AddInstallationClient, tenantId: string, installationId: string, signal: AbortSignal): Promise<InstalledNode[]> {
  const items: InstalledNode[] = [];
  let cursor: string | null = null;
  do {
    const page: Awaited<ReturnType<typeof client.listNodes>> = await client.listNodes(tenantId, installationId, cursor, signal);
    items.push(...page.items);
    cursor = page.page.nextCursor;
  } while (cursor);
  return items;
}

function Finish({ installation }: { installation: Installation }) {
  const { t } = useI18n();
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => heading.current?.focus(), []);
  return (
    <section className="panel" aria-labelledby="add-finish-title">
      <div>
        <h2 id="add-finish-title" ref={heading} tabIndex={-1}>
          {t('add.finished')}
        </h2>
        <p className="hint">{t('add.finishedLead')}</p>
      </div>
      <MissingData installation={installation} />
      <div className="actions-row">
        <Link href={`/installations/${installation.id}`} className="button-primary">
          {t('add.open')}
        </Link>
        <Link href={`${address}?customerId=${installation.customerId}`} className="button-secondary">
          {t('add.another')}
        </Link>
        <Link href={`/customers/${installation.customerId}?tab=contact`} className="button-secondary">
          {t('add.contact')}
        </Link>
      </div>
    </section>
  );
}
