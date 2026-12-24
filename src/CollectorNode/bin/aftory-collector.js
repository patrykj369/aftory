#!/usr/bin/env node
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Writes the manifest of a release (docs/87 §5), after npm ci --omit=dev or from the directory of a bundle:
//
//   npx aftory-collector manifest --release shop-3.0.1 --version 3.0.1 --application-directory . --out ../manifest.json
'use strict';

const fs = require('node:fs');
const { parseArgs } = require('node:util');
const { manifest } = require('../lib/manifest.js');
const { ScanError } = require('../lib/trees.js');

const USAGE = `aftory-collector manifest --release <id> --version <label> --application-directory <dir>
                          [--exclude <package>]... [--published-at <RFC 3339 time>] [--out <file>]

Writes the manifest of a release from the directory that ships. The application directory is the one the application
passes to start(); --exclude names a package that does not ship.
`;

class UsageError extends Error {}

function read(args) {
  let parsed;
  try {
    parsed = parseArgs({
      args, allowPositionals: true, options: {
        release: { type: 'string' }, version: { type: 'string' }, 'application-directory': { type: 'string' },
        exclude: { type: 'string', multiple: true, default: [] }, 'published-at': { type: 'string' }, out: { type: 'string' },
      },
    });
  } catch (error) {
    throw new UsageError(error.message);
  }
  const { values, positionals } = parsed;
  const { release = '', version = '', 'application-directory': directory, 'published-at': publishedAt } = values;
  if (positionals.length !== 1 || positionals[0] !== 'manifest') throw new UsageError('The command is "manifest".');
  if (!/^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$/.test(release) || !/^.{1,64}$/u.test(version) || !directory) {
    throw new UsageError('--release, --version or --application-directory is missing or not valid.');
  }
  if (publishedAt !== undefined && (!/^\d{4}-\d\d-\d\dT.*(Z|[+-]\d\d:\d\d)$/i.test(publishedAt) || Number.isNaN(Date.parse(publishedAt)))) {
    throw new UsageError('--published-at needs a time with an offset.');
  }
  return { release, version, directory, exclude: values.exclude, publishedAt, out: values.out };
}

async function main(args) {
  try {
    const { out, ...wanted } = read(args);
    const result = await manifest(wanted);
    const text = `${JSON.stringify(result, null, 2)}\n`;
    if (out === undefined) {
      process.stdout.write(text);
    } else {
      fs.writeFileSync(out, text);
      console.log(`${result.artifacts.length} trees -> ${out}`);
    }
    return 0;
  } catch (error) {
    if (error instanceof UsageError) {
      process.stderr.write(`${error.message}\n\n${USAGE}`);
      return 2;
    }
    // A directory or file that cannot be read has a message for people; anything else is a defect and keeps its stack.
    if (!(error instanceof ScanError) && error.code === undefined) throw error;
    process.stderr.write(`${error.message}\n`);
    return 1;
  }
}

main(process.argv.slice(2)).then((code) => { process.exitCode = code; });
