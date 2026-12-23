// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

/** Saves a file of the API under the name the server gives it. */
export const saveFile = (url: string, tenantId: string, fallback: string) => saveFileWith(url, { 'X-Aftory-Tenant': tenantId }, fallback);

export async function saveFileWith(url: string, headers: Record<string, string>, fallback: string) {
  const response = await fetch(url, { credentials: 'same-origin', headers });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  const href = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = href;
  a.download = decodeURIComponent(name ?? fallback).replace(/[^A-Za-z0-9._-]/g, '_');
  a.click();
  URL.revokeObjectURL(href);
}
