<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { http, captchaFields } from '../api'
import { afterLogin, homeOf } from '../session'
import { useAction } from '../form'
import CaptchaBox from '../components/CaptchaBox.vue'

const router = useRouter()
const deleted = useRoute().query.deleted === '1'
const login = ref('')
const password = ref('')
const needCaptcha = ref(false)
const captcha = ref<{ id: string; text: string } | null>(null)
const cap = ref<InstanceType<typeof CaptchaBox>>()
const challengeId = ref('')
const code = ref('')
const { busy, error, run } = useAction()

async function submit() {
  const res = await run(
    () => http.post<{ status: string; challengeId?: string }>('/api/auth/login', {
      login: login.value,
      password: password.value,
      ...captchaFields(needCaptcha.value ? captcha.value : null),
    }),
    (e) => {
      if (e.code === 'captcha_required') needCaptcha.value = true
      cap.value?.refresh()
    },
  )
  if (!res) return
  if (res.status === 'NeedSecondFactor') {
    challengeId.value = res.challengeId!
    return
  }
  await afterLogin()
  router.push(homeOf())
}

async function submitCode() {
  const ok = await run(() => http.post('/api/auth/2fa', { challengeId: challengeId.value, code: code.value.trim() }))
  if (!ok) return
  await afterLogin()
  router.push(homeOf())
}
</script>

<template>
  <div class="card narrow">
    <h1>Вход</h1>
    <p v-if="deleted" class="notice">Аккаунт удалён, персональные данные стёрты.</p>

    <form v-if="!challengeId" @submit.prevent="submit">
      <label for="login">Логин</label>
      <input id="login" v-model="login" autocomplete="username" required />
      <label for="password">Пароль</label>
      <input id="password" v-model="password" type="password" autocomplete="current-password" required />
      <CaptchaBox v-if="needCaptcha" ref="cap" v-model="captcha" />
      <p v-if="error" class="error">{{ error }}</p>
      <div class="actions">
        <button :disabled="busy">Войти</button>
        <router-link to="/register">Регистрация</router-link>
        <router-link to="/forgot">Забыли логин или пароль?</router-link>
      </div>
    </form>

    <form v-else @submit.prevent="submitCode">
      <p>Мы отправили код в SMS. Введите его, чтобы завершить вход.</p>
      <label for="code">Код из SMS</label>
      <input id="code" v-model="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required />
      <p v-if="error" class="error">{{ error }}</p>
      <div class="actions"><button :disabled="busy">Подтвердить</button></div>
    </form>
  </div>
</template>
