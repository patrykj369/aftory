// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "Connect my product" (PSCP-165, docs/107): what one press of a button prepares for aftory-connect. It uses only the
// ordinary routes with the session of the administrator, so nothing here can do more than the administrator could by hand.
import { api } from './client';
import * as baseApi from './installedBase';
import type { Installation } from './installedBase';
import type { MeasurementTool } from './measurement';
import type { Product } from './products';
import * as sourcesApi from './sources';
import type { Source } from './sources';

export type ConnectPlatform = 'win-x64' | 'linux-x64';

export const listConnectTools = (signal?: AbortSignal) => api<{ items: MeasurementTool[] }>('/connect-tools', { signal }).then((r) => r.items);
export const connectToolHref = (platform: ConnectPlatform) => `/api/v1/connect-tools/${platform}`;

export type PrepareClient = Pick<
  typeof baseApi,
  'listCustomers' | 'createCustomer' | 'listInstallations' | 'createInstallation' | 'reinstateInstallation' | 'listNodes' | 'createNode' | 'recordTopology'
> &
  Pick<typeof sourcesApi, 'listSources' | 'getSource' | 'createSource' | 'setSourceScope' | 'activateSource' | 'issueCredential' | 'revokeCredential'>;

export const trialCustomer = 'own-test';
export const trialNode = 'my-computer';
export const trialInstallation = (product: Pick<Product, 'externalId'>) => `own-test-${product.externalId}`.slice(0, 128);
/** How long the code works. Long enough to come back to it, short enough not to be forgotten. */
export const codeDays = 7;

/** The two sources of a trial are found again by name; the identifier in it does not depend on the language of the person. */
export const trialSources = (product: Pick<Product, 'externalId'>) => ({
  build: `aftory-connect ${product.externalId}: build`,
  runtime: `aftory-connect ${product.externalId}: runtime`,
});

export interface Trial {
  installation: Installation;
  build: Source;
  runtime: Source;
}

/** What an earlier press of the button left, or null when the product has no trial now. */
export async function findTrial(
  tenantId: string,
  product: Product,
  client: Pick<PrepareClient, 'listInstallations' | 'listSources'>,
  signal?: AbortSignal,
): Promise<Trial | null> {
  const names = trialSources(product);
  const [installation, sources] = await Promise.all([ownInstallation(tenantId, product, client, signal), client.listSources(tenantId, signal)]);
  const named = (name: string) => sources.find((s) => s.name === name && s.status === 'active');
  const [build, runtime] = [named(names.build), named(names.runtime)];
  return installation?.status === 'active' && build && runtime ? { installation, build, runtime } : null;
}

async function ownInstallation(tenantId: string, product: Product, client: Pick<PrepareClient, 'listInstallations'>, signal?: AbortSignal) {
  const wanted = trialInstallation(product);
  let cursor: string | null = null;
  do {
    const page = await client.listInstallations(tenantId, { productId: product.id, includeDecommissioned: true }, cursor, signal);
    const found = page.items.find((i) => i.externalId === wanted);
    if (found) return found;
    cursor = page.page.nextCursor;
  } while (cursor);
  return null;
}

/**
 * Prepares a test installation of the organisation itself with one server, and two sources for it, then issues their tokens.
 * Every part is looked for before it is made, so a press that failed half way can simply be repeated. Earlier tokens of these
 * two sources stop working: there is one valid code at a time.
 */
export async function prepareTrial(
  tenantId: string,
  product: Product,
  words: { customer: string; reason: string },
  client: PrepareClient,
): Promise<{ trial: Trial; tokens: { build: string; runtime: string } }> {
  let installation = await ownInstallation(tenantId, product, client);
  if (installation && installation.status !== 'active') installation = await client.reinstateInstallation(tenantId, installation.id, words.reason);
  if (!installation) {
    const customers = await client.listCustomers(tenantId, true, null, undefined, trialCustomer);
    const customer =
      customers.items.find((c) => c.externalId === trialCustomer) ??
      (await client.createCustomer(tenantId, { externalId: trialCustomer, name: words.customer }));
    installation = await client.createInstallation(tenantId, {
      externalId: trialInstallation(product),
      customerId: customer.id,
      productId: product.id,
      environment: 'test',
    });
  }
  const nodes = await client.listNodes(tenantId, installation.id, null);
  if (!nodes.items.some((n) => n.externalId === trialNode))
    await client.createNode(tenantId, installation.id, { externalId: trialNode, nodeType: 'workstation' });
  // The list of servers of this installation is known by definition: the one computer the trial runs on.
  await client.recordTopology(tenantId, installation.id, {
    nodeExternalIds: [trialNode],
    confirmedAt: new Date().toISOString(),
    source: 'operator-inventory',
  });

  const known = await client.listSources(tenantId);
  const names = trialSources(product);
  const ready = async (name: string, type: 'pipeline' | 'collector', kind: 'pipeline' | 'runtime') => {
    const found = known.find((s) => s.name === name && s.status !== 'revoked');
    const { id } = found ?? (await client.createSource(tenantId, { name, type, allowedKinds: [kind] })).source;
    await client.setSourceScope(tenantId, id, [installation.id], []);
    const { source, credentials } = await client.activateSource(tenantId, id);
    for (const c of credentials.filter((c) => c.state === 'active')) await client.revokeCredential(tenantId, id, c.id);
    return { source, token: (await client.issueCredential(tenantId, id, codeDays)).token };
  };
  const build = await ready(names.build, 'pipeline', 'pipeline');
  const runtime = await ready(names.runtime, 'collector', 'runtime');
  return { trial: { installation, build: build.source, runtime: runtime.source }, tokens: { build: build.token, runtime: runtime.token } };
}

/** Ends a trial: both tokens stop working and the test installation no longer counts. Releases and measurements stay. */
export async function endTrial(
  tenantId: string,
  trial: Trial,
  words: { reason: string; evidence: string },
  client: Pick<typeof baseApi, 'decommissionInstallation'> & Pick<typeof sourcesApi, 'revokeSource'>,
) {
  for (const source of [trial.build, trial.runtime]) await client.revokeSource(tenantId, source.id, words.reason);
  await client.decommissionInstallation(tenantId, trial.installation.id, words.reason, words.evidence);
}

/** The text a person pastes into aftory-connect; src/Connect/SetupCode.cs reads it. */
export function setupCode(address: string, product: Product, trial: Trial, tokens: { build: string; runtime: string }, language: string): string {
  const json = JSON.stringify({
    url: address,
    product: product.externalId,
    installation: trial.installation.externalId,
    node: trialNode,
    build: tokens.build,
    runtime: tokens.runtime,
    lang: language,
  });
  const bytes = String.fromCharCode(...new TextEncoder().encode(json));
  return `aftory-setup-1.${btoa(bytes).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')}`;
}

/** aftory-connect sends tokens only over https, or to this very computer (SetupCode.cs). */
export const codeWorksFrom = (address: string) => {
  const { protocol, hostname } = new URL(address);
  return protocol === 'https:' || hostname === 'localhost' || hostname === '[::1]' || /^127\./.test(hostname);
};
