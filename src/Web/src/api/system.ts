// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Thin typed client. The UI only displays what the API returns; it never derives security state.

export interface SystemInfo {
  product: string;
  version: string;
  apiVersion: string;
}

export async function fetchSystemInfo(signal?: AbortSignal): Promise<SystemInfo> {
  const response = await fetch('/api/v1/system/info', { signal, headers: { Accept: 'application/json' } });
  if (!response.ok) throw new Error(`API responded ${response.status}`);
  return (await response.json()) as SystemInfo;
}
