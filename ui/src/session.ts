import { reactive } from 'vue'
import { http, resetCsrf, type Profile } from './api'

// Состояние входа. Хранится только в памяти страницы; источник правды — серверная сессия.
export const session = reactive<{ profile: Profile | null; loaded: boolean }>({ profile: null, loaded: false })

export async function loadProfile(): Promise<void> {
  try {
    session.profile = await http.get<Profile>('/api/me')
  } catch {
    session.profile = null
  } finally {
    session.loaded = true
  }
}

export async function logout(): Promise<void> {
  try {
    await http.post('/api/auth/logout')
  } catch {
    // 401 — сессия уже недействительна на сервере; для пользователя результат тот же: он вышел
  } finally {
    session.profile = null
    resetCsrf()
  }
}

/** Стартовая страница по роли: администратору — панель управления, клиенту — аренда. */
export function homeOf(): string {
  if (!session.profile) return '/login'
  return session.profile.role === 'Admin' ? '/admin' : '/rent'
}

/** Вызывается после успешного входа: токен CSRF меняется вместе с пользователем. */
export async function afterLogin(): Promise<void> {
  resetCsrf()
  await loadProfile()
}
