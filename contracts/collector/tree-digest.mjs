// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Reference for the tree digest (PSCP-105, ADR-033, docs/85 §3.4): one SHA-256 for a directory of source files, so that a
// release made of thousands of files is a few artifacts. tree-digest.v1.json has the cases every implementation must give.

import { createHash } from 'node:crypto';

const HEADER = 'aftory-tree-v1\n';

/** Whether a path can stand in the list: relative, forward slashes, nothing that could be read in two ways. */
const valid = (path) => path.length > 0 && path.isWellFormed() && !/[\\\u0000-\u001f\u007f]/.test(path) && path.split('/').every((s) => s !== '' && s !== '.' && s !== '..');

/**
 * @param {{path: string, sha256: string}[]} files the selected files, in any order
 * @returns {string} lower-case hex; throws where an SDK or a manifest must not name a digest at all
 */
export function treeDigest(files) {
  if (files.length === 0) throw new Error('empty_tree');
  const lines = files.map(({ path, sha256 }) => {
    if (!valid(path)) throw new Error('invalid_path');
    if (!/^[0-9a-f]{64}$/.test(sha256)) throw new Error('invalid_digest');
    return { key: Buffer.from(path, 'utf8'), line: `${sha256}  ${path}\n` };
  });
  // By the bytes of the path: no language's own idea of alphabetical order.
  lines.sort((a, b) => Buffer.compare(a.key, b.key));
  if (lines.some((l, i) => i > 0 && l.key.equals(lines[i - 1].key))) throw new Error('duplicate_path');
  const hash = createHash('sha256').update(HEADER);
  for (const { line } of lines) hash.update(line, 'utf8');
  return hash.digest('hex');
}
