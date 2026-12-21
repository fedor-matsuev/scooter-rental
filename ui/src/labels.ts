// Человекочитаемые подписи для кодов, которые приходят с сервера.
// Неизвестный код показывается как есть, чтобы новое значение не превратилось в пустую ячейку.

const vehicleStatus: Record<string, string> = { Available: 'свободен', Rented: 'в аренде', Maintenance: 'на обслуживании' }
const role: Record<string, string> = { Customer: 'клиент', Admin: 'администратор' }
const accountStatus: Record<string, string> = { PendingPhone: 'ждёт подтверждения', Active: 'активен', Blocked: 'заблокирован', Deleted: 'удалён' }
const auditAction: Record<string, string> = {
  register: 'регистрация',
  'phone-confirmed': 'номер подтверждён',
  login: 'вход',
  'login-2fa': 'вход по SMS-коду',
  'login-failed': 'неудачный вход',
  'login-reminded': 'напоминание логина',
  'login-changed': 'смена логина',
  'password-changed': 'смена пароля',
  'password-reset': 'сброс пароля',
  'reset-requested': 'запрос сброса пароля',
  '2fa-on': 'включён вход по SMS',
  '2fa-off': 'выключен вход по SMS',
  'top-up': 'пополнение баланса',
  'rental-started': 'начало аренды',
  'rental-finished': 'конец аренды',
  'station-added': 'добавлена станция',
  'vehicle-added': 'добавлен транспорт',
  'vehicle-maintenance': 'транспорт на обслуживании',
  'vehicle-service-done': 'транспорт на линии',
  'vehicle-recharged': 'самокат заряжен',
  'account-blocked': 'аккаунт заблокирован',
  'account-unblocked': 'аккаунт разблокирован',
  'account-deleted': 'аккаунт удалён владельцем',
  'name-changed': 'смена ФИО',
}

const pick = (map: Record<string, string>) => (code: string) => map[code] ?? code

export const vehicleStatusLabel = pick(vehicleStatus)
export const roleLabel = pick(role)
export const accountStatusLabel = pick(accountStatus)
export const auditActionLabel = pick(auditAction)

/** Неудачи и блокировки выделяются в журнале цветом: их администратор должен заметить первыми. */
export const isAlarming = (action: string) => action === 'login-failed' || action === 'account-blocked'

/** Делит название на части, чтобы код вида «B-003» не переносился по дефису (без v-html — текст остаётся текстом). */
export function splitCodes(text: string): { text: string; code: boolean }[] {
  return text.split(/(\b[A-ZА-ЯЁ]+-\d+\b)/u).filter(p => p.length > 0)
    .map(p => ({ text: p, code: /^[A-ZА-ЯЁ]+-\d+$/u.test(p) }))
}
