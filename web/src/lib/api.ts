// Small fetch wrapper: same-origin cookies, CSRF header on every change, friendly errors.
let csrf: string | null = null

export class ApiError extends Error {
  constructor(message: string, public status: number) {
    super(message)
  }
}

export async function refreshCsrf() {
  const r = await fetch('/api/auth/csrf', { credentials: 'same-origin' })
  const j = await r.json()
  csrf = j.token
}

export async function api<T = unknown>(path: string, options: { method?: string; body?: unknown } = {}): Promise<T> {
  const method = options.method ?? 'GET'
  if (method !== 'GET' && !csrf) await refreshCsrf()
  const res = await fetch(path, {
    method,
    credentials: 'same-origin',
    headers: {
      ...(options.body !== undefined ? { 'Content-Type': 'application/json' } : {}),
      ...(method !== 'GET' && csrf ? { 'X-CSRF-TOKEN': csrf } : {}),
    },
    body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
  })
  if (res.status === 401) throw new ApiError('Please sign in.', 401)
  if (res.status === 429) throw new ApiError('Too many requests. Wait a minute and try again.', 429)
  const type = res.headers.get('content-type') ?? ''
  const data = type.includes('json') ? await res.json() : await res.text()
  if (!res.ok) {
    if (res.status === 400 && typeof data === 'object' && data?.error?.includes('security token')) {
      await refreshCsrf()
    }
    throw new ApiError((typeof data === 'object' && (data?.error || data?.title)) || 'Something went wrong.', res.status)
  }
  return data as T
}

export const get = <T,>(p: string) => api<T>(p)
export const post = <T,>(p: string, body?: unknown) => api<T>(p, { method: 'POST', body: body ?? {} })
export const put = <T,>(p: string, body?: unknown) => api<T>(p, { method: 'PUT', body: body ?? {} })
export const del = <T,>(p: string) => api<T>(p, { method: 'DELETE' })
