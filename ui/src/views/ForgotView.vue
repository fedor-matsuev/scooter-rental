<script setup lang="ts">
import { ref } from 'vue'
import { http, captchaFields } from '../api'
import { useAction } from '../form'
import CaptchaBox from '../components/CaptchaBox.vue'

type Mode = 'password' | 'login'
const mode = ref<Mode>('password')
const step = ref<'ask' | 'code' | 'new' | 'done'>('ask')

const identifier = ref('')
const phone = ref('')
const captcha = ref<{ id: string; text: string } | null>(null)
const cap = ref<InstanceType<typeof CaptchaBox>>()
const challengeId = ref('')
const code = ref('')
const resetToken = ref('')
const newPassword = ref('')
const { busy, error, notice, run } = useAction()

function switchMode(m: Mode) {
  mode.value = m
  step.value = 'ask'
  error.value = ''
  notice.value = ''
  cap.value?.refresh()
}

async function ask() {
  if (mode.value === 'login') {
    const ok = await run(() => http.post('/api/auth/login/remind', { phone: phone.value, ...captchaFields(captcha.value) }),
      () => cap.value?.refresh())
    if (ok) notice.value = 'Если этот номер зарегистрирован, мы отправили SMS с логином.'
    cap.value?.refresh()
    return
  }
  const res = await run(
    () => http.post<{ challengeId: string }>('/api/auth/password/forgot', { loginOrPhone: identifier.value, ...captchaFields(captcha.value) }),
    () => cap.value?.refresh(),
  )
  if (res) {
    challengeId.value = res.challengeId
    step.value = 'code'
  }
}

async function verify() {
  const res = await run(() => http.post<{ resetToken: string }>('/api/auth/password/verify', { challengeId: challengeId.value, code: code.value.trim() }))
  if (res) {
    resetToken.value = res.resetToken
    step.value = 'new'
  }
}

async function reset() {
  const ok = await run(() => http.post('/api/auth/password/reset', { resetToken: resetToken.value, newPassword: newPassword.value }))
  if (ok) step.value = 'done'
}
</script>

<template>
  <div class="card narrow">
    <h1>Восстановление доступа</h1>

    <div class="tabs">
      <button :class="{ on: mode === 'password' }" @click="switchMode('password')">Забыл пароль</button>
      <button :class="{ on: mode === 'login' }" @click="switchMode('login')">Забыл логин</button>
    </div>

    <form v-if="step === 'ask'" @submit.prevent="ask">
      <template v-if="mode === 'password'">
        <label for="id">Логин или номер телефона</label>
        <input id="id" v-model="identifier" required />
        <p class="muted">Ответ всегда одинаковый, есть такой аккаунт или нет, — так мы не раскрываем, кто у нас зарегистрирован.</p>
      </template>
      <template v-else>
        <label for="phone">Номер телефона из аккаунта</label>
        <input id="phone" v-model="phone" type="tel" required />
      </template>
      <CaptchaBox ref="cap" v-model="captcha" />
      <p v-if="error" class="error">{{ error }}</p>
      <p v-if="notice" class="notice">{{ notice }}</p>
      <div class="actions"><button :disabled="busy">Получить SMS</button><router-link to="/login">Назад</router-link></div>
    </form>

    <form v-else-if="step === 'code'" @submit.prevent="verify">
      <p>Если аккаунт существует, на его номер отправлен код. Введите его.</p>
      <label for="code">Код из SMS</label>
      <input id="code" v-model="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required />
      <p v-if="error" class="error">{{ error }}</p>
      <div class="actions"><button :disabled="busy">Продолжить</button></div>
    </form>

    <form v-else-if="step === 'new'" @submit.prevent="reset">
      <label for="np">Новый пароль (не короче 12 символов)</label>
      <input id="np" v-model="newPassword" type="password" autocomplete="new-password" required minlength="12" maxlength="128" />
      <p v-if="error" class="error">{{ error }}</p>
      <div class="actions"><button :disabled="busy">Сменить пароль</button></div>
    </form>

    <div v-else>
      <p class="notice">Пароль изменён, все старые сеансы завершены. Мы отправили SMS-уведомление.</p>
      <div class="actions"><router-link to="/login">Войти</router-link></div>
    </div>
  </div>
</template>
