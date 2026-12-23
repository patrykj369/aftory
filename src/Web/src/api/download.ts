// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

/** Saves a file of the API under the name the server gives it. */
export async function saveFile(url: string, tenantId: string, fallback: string) {
  const response = await fetch(url, { credentials: 'same-origin', headers: { 'X-Aftory-Tenant': tenantId } });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  saveBlob(await response.blob(), decodeURIComponent(name ?? fallback));
}

export function saveBlob(blob: Blob, name: string) {
  const href = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = href;
  a.download = name.replace(/[^A-Za-z0-9._-]/g, '_');
  a.click();
  URL.revokeObjectURL(href);
}
