<script setup lang="ts">
import { ref } from 'vue'
import { http, captchaFields } from '../api'
import { useAction } from '../form'
import CaptchaBox from '../components/CaptchaBox.vue'

const form = ref({ fullName: '', login: '', phone: '', password: '' })
const captcha = ref<{ id: string; text: string } | null>(null)
const cap = ref<InstanceType<typeof CaptchaBox>>()
const challengeId = ref('')
const code = ref('')
const done = ref(false)
const { busy, error, run } = useAction()

async function submit() {
  const res = await run(
    () => http.post<{ challengeId: string }>('/api/auth/register', { ...form.value, ...captchaFields(captcha.value) }),
    () => cap.value?.refresh(),
  )
  if (res) challengeId.value = res.challengeId
}

async function confirm() {
  const ok = await run(() => http.post('/api/auth/register/confirm', { challengeId: challengeId.value, code: code.value.trim() }))
  if (ok) done.value = true
}
</script>

<template>
  <div class="card narrow">
    <h1>Регистрация</h1>

    <div v-if="done">
      <p class="notice">Номер подтверждён, аккаунт создан.</p>
      <div class="actions"><router-link to="/login">Войти</router-link></div>
    </div>

    <form v-else-if="!challengeId" @submit.prevent="submit">
      <label for="fullName">ФИО</label>
      <input id="fullName" v-model="form.fullName" autocomplete="name" required />
      <label for="login">Логин (латиница, цифры, _)</label>
      <input id="login" v-model="form.login" autocomplete="username" required minlength="3" maxlength="32" />
      <label for="phone">Мобильный телефон</label>
      <input id="phone" v-model="form.phone" type="tel" autocomplete="tel" placeholder="+7 916 123-45-67" required />
      <label for="password">Пароль (не короче 12 символов)</label>
      <input id="password" v-model="form.password" type="password" autocomplete="new-password" required minlength="12" maxlength="128" />
      <p class="muted">Лучше длинная фраза из нескольких слов, чем короткий пароль со значками.</p>
      <CaptchaBox ref="cap" v-model="captcha" />
      <p v-if="error" class="error">{{ error }}</p>
      <div class="actions">
        <button :disabled="busy">Получить код в SMS</button>
        <router-link to="/login">Уже есть аккаунт</router-link>
      </div>
    </form>

    <form v-else @submit.prevent="confirm">
      <p>Мы отправили SMS с кодом на ваш номер. Код действует 5 минут, попыток — 3.</p>
      <label for="code">Код из SMS</label>
      <input id="code" v-model="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required />
      <p v-if="error" class="error">{{ error }}</p>
      <div class="actions"><button :disabled="busy">Подтвердить номер</button></div>
    </form>
  </div>
</template>
