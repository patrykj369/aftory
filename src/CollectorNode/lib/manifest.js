// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The manifest of a release (docs/87 §5), from the directory that ships.
'use strict';

const trees = require('./trees.js');

async function manifest({ release, version, directory, exclude = [], publishedAt }) {
  const { trees: found, unnamed } = await trees.scan(directory, new trees.Pace(async () => {}), exclude);
  if (unnamed > 0) throw new trees.ScanError(`${unnamed} directories in node_modules have code but no name and version in package.json.`);
  if (!found.some((t) => t.app)) throw new trees.ScanError('No code in the application directory.');
  const artifacts = trees.artifacts(found);
  const broken = artifacts.filter((a) => a.digest === null).map((a) => a.name);
  if (broken.length > 0) throw new trees.ScanError(`Files cannot be read, or copies of one package differ: ${broken.join(', ')}.`);
  return {
    schemaVersion: 1, releaseExternalId: release, versionLabel: version, identity: 'tree digest of the application and of each package (ADR-033)',
    ...(publishedAt ? { publishedAt } : {}),
    artifacts: artifacts.map((a) => ({ name: a.name, algorithm: 'sha256', digest: a.digest })),
  };
}

module.exports = { manifest };
