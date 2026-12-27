// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Identifiers a person does not have to invent (PSCP-162): worked out from names, always shown and open to change before saving.
import type { Environment } from '../api/installedBase';

const maxLength = 128;

/** What the API takes (InstalledBaseEndpoints, ExternalIdRule), for the pattern of an input. */
export const identifierPattern = '[A-Za-z0-9][A-Za-z0-9._:/\\-]*';

/** "Szpital Północny Sp. z o.o." becomes "szpital-polnocny-sp-z-o-o"; empty when no letter of the name can be used. */
export const identifierFrom = (name: string) =>
  name
    .toLowerCase()
    .replace(/ł/g, 'l')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .slice(0, maxLength)
    .replace(/^-|-$/g, '');

const environmentPart: Record<Environment, string> = { production: 'prod', staging: 'staging', test: 'test', other: 'other' };

/** Customer, product and environment, with the first free number when the customer already has such an installation. */
export function installationIdentifier(customerId: string, productId: string, environment: Environment, taken: readonly string[]): string {
  const wanted = `${customerId}-${productId}-${environmentPart[environment]}`.slice(0, maxLength);
  if (!taken.includes(wanted)) return wanted;
  for (let n = 2; ; n++) {
    const next = `${wanted.slice(0, maxLength - 5)}-${n}`;
    if (!taken.includes(next)) return next;
  }
}
