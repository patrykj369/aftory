// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Release } from '../api/products';

/**
 * What to call releases where the version label stands alone. Two builds of a product may share a label; then the identifier
 * goes with it, or a person could not tell which one they choose. The server names releases in its answers the same way.
 */
export function releaseNames(releases: readonly Pick<Release, 'id' | 'versionLabel' | 'releaseExternalId'>[]): ReadonlyMap<string, string> {
  const times = new Map<string, number>();
  for (const r of releases) times.set(r.versionLabel, (times.get(r.versionLabel) ?? 0) + 1);
  return new Map(releases.map((r) => [r.id, (times.get(r.versionLabel) ?? 0) > 1 ? `${r.versionLabel} (${r.releaseExternalId})` : r.versionLabel]));
}

/** Releases to choose from; a long list is searched by the identifier as well. */
export function releaseOptions(releases: readonly Pick<Release, 'id' | 'versionLabel' | 'releaseExternalId'>[]) {
  const names = releaseNames(releases);
  return releases.map((r) => ({ value: r.id, label: names.get(r.id) ?? r.versionLabel, hint: r.releaseExternalId }));
}
