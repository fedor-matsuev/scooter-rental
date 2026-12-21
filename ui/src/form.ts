import { ref } from 'vue'
import { ApiError } from './api'

/** Общая обвязка форм: индикатор «занято», текст ошибки и признак «нужна новая капча». */
export function useAction() {
  const busy = ref(false)
  const error = ref('')
  const notice = ref('')

  async function run<T>(fn: () => Promise<T>, onError?: (e: ApiError) => void): Promise<T | undefined> {
    busy.value = true
    error.value = ''
    notice.value = ''
    try {
      return await fn()
    } catch (e) {
      if (e instanceof ApiError) {
        error.value = e.message
        onError?.(e)
        if (e.status === 401 && e.code === 'unauthenticated') window.location.assign('/login')
      } else {
        error.value = 'Нет связи с сервером'
      }
      return undefined
    } finally {
      busy.value = false
    }
  }

  return { busy, error, notice, run }
}
