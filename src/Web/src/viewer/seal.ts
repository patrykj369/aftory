// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Opens what Aftory.Domain.CustomerAccess.SnapshotSeal seals (docs/84 §4): JWE in compact form, direct key, A256GCM,
// DEFLATE. Both sides are tested against contracts/fixtures/customer-view.
import type { SnapshotDocument } from '../api/customerView';

/** The snapshot version this page understands; Aftory raises it when an older page could misread a newer snapshot. */
const VERSION = 1;

export type SealProblem = 'wrong_key' | 'outdated' | 'browser';

export class SealError extends Error {
  constructor(readonly problem: SealProblem) {
    super(problem);
  }
}

const utf8 = new TextEncoder();

export function fromBase64(text: string): Uint8Array<ArrayBuffer> {
  const binary = atob(text.replace(/-/g, '+').replace(/_/g, '/'));
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return bytes;
}

async function keyFrom(secret: string) {
  const material = await crypto.subtle.importKey('raw', utf8.encode(secret), 'HKDF', false, ['deriveKey']);
  const params = { name: 'HKDF', hash: 'SHA-256', salt: new Uint8Array(0), info: utf8.encode('aftory customer view v1') };
  return crypto.subtle.deriveKey(params, material, { name: 'AES-GCM', length: 256 }, false, ['decrypt']);
}

export async function openSnapshot(secret: string, sealed: string): Promise<SnapshotDocument> {
  // Browsers offer decryption only on https, on localhost and in local files.
  if (!globalThis.crypto?.subtle || typeof DecompressionStream === 'undefined') throw new SealError('browser');
  let text: string;
  try {
    const [header = '', , nonce = '', cipher = '', tag = '', ...rest] = sealed.trim().split('.');
    const { alg, enc, zip } = JSON.parse(new TextDecoder().decode(fromBase64(header))) as Record<string, unknown>;
    if (alg !== 'dir' || enc !== 'A256GCM' || zip !== 'DEF' || rest.length > 0) throw new Error('Unknown format');
    const body = fromBase64(cipher);
    const mac = fromBase64(tag);
    const data = new Uint8Array(body.length + mac.length);
    data.set(body);
    data.set(mac, body.length);
    const packed = await crypto.subtle.decrypt(
      { name: 'AES-GCM', iv: fromBase64(nonce), additionalData: utf8.encode(header), tagLength: 128 },
      await keyFrom(secret),
      data,
    );
    text = await new Response(new Blob([packed]).stream().pipeThrough(new DecompressionStream('deflate-raw'))).text();
  } catch {
    // A wrong key, a changed byte and a cut-off download all look the same, on purpose of the cipher.
    throw new SealError('wrong_key');
  }

  const document = JSON.parse(text) as SnapshotDocument;
  if (document.version !== VERSION) throw new SealError('outdated');
  return document;
}

/** A code typed by hand: any case and grouping, and the letters that Crockford's Base32 reads as digits. */
export function normaliseCode(typed: string): string {
  const plain = typed
    .toUpperCase()
    .replace(/O/g, '0')
    .replace(/[IL]/g, '1')
    .replace(/[^0-9A-Z]/g, '');
  return plain.match(/.{1,4}/g)?.join('-') ?? '';
}
