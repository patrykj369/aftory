// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Same-origin fetch wrapper for the BFF API (docs/06 §1). The session lives in an HttpOnly
// cookie the script cannot read; writes carry the CSRF token, and tenant-scoped calls name the
// selected tenant, which the server checks against the caller's own memberships.

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly detail?: string,
    /** Field errors of a 400 validation problem, keyed by field (for example "artifacts[2].digest"). */
    readonly errors?: Record<string, string[]>,
    /** A stable machine-readable cause some problems carry, for example "unauthorized" from an integration or "key_revoked". */
    readonly code?: string,
    /** What the server itself wrote, in English, for code that looks for a cause in the text; detail and errors may be translated. */
    readonly said: string = [detail ?? '', ...Object.values(errors ?? {}).flat()].join(' '),
  ) {
    super(`API responded ${status}`);
  }
}

/** The error of a refused request, in the language of the screen. The words are loaded only when something is refused. */
export async function refusal(status: number, detail?: string, errors?: Record<string, string[]>, code?: string): Promise<ApiError> {
  const plain = new ApiError(status, detail, errors, code);
  if (document.documentElement.lang !== 'pl' || (!detail && !errors)) return plain;
  try {
    const { serverText } = await import('../i18n/serverMessages');
    const translated = errors && Object.fromEntries(Object.entries(errors).map(([field, texts]) => [field, texts.map((x) => serverText(x))]));
    return new ApiError(status, detail && serverText(detail), translated, code, plain.said);
  } catch {
    return plain;
  }
}

let csrfToken: string | null = null;

/** Forget the CSRF token: it is bound to the signed-in user, so it changes with the session. */
export function resetCsrf() {
  csrfToken = null;
}

async function csrf(): Promise<string> {
  if (csrfToken) return csrfToken;
  const response = await fetch('/api/v1/auth/csrf', { credentials: 'same-origin', headers: { Accept: 'application/json' } });
  if (!response.ok) throw new ApiError(response.status);
  csrfToken = ((await response.json()) as { token: string }).token;
  return csrfToken;
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  tenantId?: string | null;
  signal?: AbortSignal;
  /** Sends a document as is (for example an SBOM file) instead of JSON-encoding body. */
  raw?: { body: Blob | string; contentType: string };
  /** Sends multipart/form-data; the browser sets the boundary. */
  form?: FormData;
  /** A route for people who may not be signed in yet: without a session there is no CSRF token to send. */
  anonymous?: boolean;
  /** Extra request headers, for example If-Match on a revision write. */
  headers?: Record<string, string>;
}

export async function api<T>(
  path: string,
  { method = 'GET', body, tenantId, signal, raw, form, anonymous = false, headers: extra }: RequestOptions = {},
): Promise<T> {
  const headers: Record<string, string> = { ...extra, Accept: 'application/json' };
  if (raw) headers['Content-Type'] = raw.contentType;
  // With form data, fetch sets multipart/form-data and its boundary itself.
  else if (body !== undefined && !form) headers['Content-Type'] = 'application/json';
  if (tenantId) headers['X-Aftory-Tenant'] = tenantId;
  if (method !== 'GET') {
    const token = await csrf().catch((e: unknown) => {
      if (anonymous && e instanceof ApiError && e.status === 401) return null;
      throw e;
    });
    if (token) headers['X-CSRF-TOKEN'] = token;
  }

  const response = await fetch(`/api/v1${path}`, {
    method,
    headers,
    credentials: 'same-origin',
    body: raw ? raw.body : form ? form : body === undefined ? undefined : JSON.stringify(body),
    signal,
  });
  if (!response.ok) {
    let problem: { detail?: string; errors?: Record<string, string[]>; code?: string; reason?: string } = {};
    try {
      problem = (await response.json()) as typeof problem;
    } catch {
      problem = {};
    }
    // Some refusals name their cause as "reason" (an ingest or offline report refusal, docs/60) instead of "code".
    const code = typeof problem.code === 'string' ? problem.code : typeof problem.reason === 'string' ? problem.reason : undefined;
    throw await refusal(response.status, problem.detail, problem.errors, code);
  }
  // 204, and a 202 that only says the request was queued, carry no body.
  if (response.status === 204 || response.headers.get('Content-Length') === '0') return undefined as T;
  return (await response.json()) as T;
}
