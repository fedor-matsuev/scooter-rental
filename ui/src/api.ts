// Единственное место, где интерфейс разговаривает с сервером.
// Безопасность: сессия живёт в HttpOnly-cookie (JavaScript её не видит), токены в localStorage не хранятся;
// от CSRF защищает заголовок X-XSRF-TOKEN, который сервер выдаёт на /api/csrf.

export class ApiError extends Error {
  constructor(public status: number, public code: string, message: string) {
    super(message)
  }
}

let csrfToken: string | null = null

/** Токен привязан к пользователю: после входа и выхода его нужно получить заново. */
export function resetCsrf(): void {
  csrfToken = null
}

async function ensureCsrf(): Promise<string> {
  if (csrfToken) return csrfToken
  const res = await fetch('/api/csrf', { credentials: 'same-origin' })
  if (!res.ok) throw new ApiError(res.status, 'csrf', 'Не удалось получить токен защиты')
  csrfToken = (await res.json()).token as string
  return csrfToken
}

// Вызывается, когда сервер сообщил, что сессии больше нет (истекла, отозвана, аккаунт заблокирован).
let sessionLost: (() => void) | null = null
export function onSessionLost(handler: () => void): void {
  sessionLost = handler
}

async function request<T>(method: string, url: string, body?: unknown, retried = false): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (method !== 'GET') headers['X-XSRF-TOKEN'] = await ensureCsrf()

  const res = await fetch(url, {
    method,
    headers,
    credentials: 'same-origin',
    body: body === undefined ? undefined : JSON.stringify(body),
  })

  let data: any = null
  try {
    data = await res.json()
  } catch {
    /* пустое тело */
  }

  if (!res.ok) {
    // токен мог устареть (например, после входа): один раз обновляем и повторяем
    if (res.status === 400 && data?.code === 'csrf' && !retried) {
      resetCsrf()
      return request<T>(method, url, body, true)
    }
    if (res.status === 401 && data?.code === 'unauthenticated') sessionLost?.()
    throw new ApiError(res.status, data?.code ?? 'error', data?.message ?? 'Ошибка запроса')
  }
  return data as T
}

export const http = {
  get: <T>(url: string) => request<T>('GET', url),
  post: <T>(url: string, body?: unknown) => request<T>('POST', url, body ?? {}),
}

// ───────── типы ответов ─────────
export interface Captcha { id: string; image: string }
export interface Profile {
  accountId: string; fullName: string; login: string; phone: string; role: 'Customer' | 'Admin'
  twoFactorEnabled: boolean; balance: number | null; debt: number | null
}
export interface Station { id: string; name: string; capacity: number; occupied: number }
export interface Vehicle {
  id: string; code: string; model: string; kind: string; status: string
  chargePercent: number | null; stationId: string | null; stationName: string | null
}
export interface Rental {
  id: string; vehicleId: string; vehicleName: string; tariffName: string
  startedAt: string; finishedAt: string | null; distanceKm: number | null; cost: number | null
}
export interface AccountRow { id: string; fullName: string; login: string; phone: string; role: string; status: string }
export interface RevenueRow { kind: string; rides: number; revenue: number }
export interface AuditRow { at: string; action: string; accountId: string | null; login: string | null; details: string | null }

export const captchaFields = (c: { id: string; text: string } | null) =>
  c ? { captchaId: c.id, captchaText: c.text } : {}

export const money = (v: number | null | undefined) =>
  v == null ? '—' : new Intl.NumberFormat('ru-RU', { style: 'currency', currency: 'RUB' }).format(v)

export const dateTime = (iso: string | null) =>
  iso ? new Intl.DateTimeFormat('ru-RU', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(iso)) : '—'
