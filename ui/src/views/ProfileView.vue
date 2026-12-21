<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { http, resetCsrf } from '../api'
import { session, loadProfile } from '../session'
import { useAction } from '../form'

const router = useRouter()
const fullName = ref(session.profile?.fullName ?? '')
const deletePassword = ref('')
const deleteConfirmed = ref(false)
const n = useAction()
const del = useAction()

async function rename() {
  const ok = await n.run(() => http.post('/api/me/name', { fullName: fullName.value }))
  if (ok) {
    n.notice.value = 'ФИО сохранено'
    await loadProfile()
  }
}

// удаление аккаунта (152-ФЗ): данные стираются, сессии завершаются, восстановить нельзя
async function deleteAccount() {
  const ok = await del.run(() => http.post('/api/me/delete', { password: deletePassword.value }))
  if (ok) {
    session.profile = null
    resetCsrf()
    await router.push({ path: '/login', query: { deleted: '1' } })
  }
}

const newLogin = ref('')
const loginPassword = ref('')
const oldPassword = ref('')
const newPassword = ref('')
const twoFaPassword = ref('')
const a = useAction()
const b = useAction()
const c = useAction()

async function changeLogin() {
  const ok = await a.run(() => http.post('/api/me/login', { newLogin: newLogin.value, password: loginPassword.value }))
  if (ok) {
    a.notice.value = 'Логин изменён, на ваш номер отправлено уведомление'
    newLogin.value = loginPassword.value = ''
    await loadProfile()
  }
}

async function changePassword() {
  const ok = await b.run(() => http.post('/api/me/password', { oldPassword: oldPassword.value, newPassword: newPassword.value }))
  if (ok) {
    b.notice.value = 'Пароль изменён. С остальных устройств вы вышли.'
    oldPassword.value = newPassword.value = ''
  }
}

async function toggleTwoFactor() {
  const enable = !session.profile?.twoFactorEnabled
  const ok = await c.run(() => http.post('/api/me/2fa', { enabled: enable, password: twoFaPassword.value }))
  if (ok) {
    c.notice.value = enable ? 'Двухфакторный вход включён' : 'Двухфакторный вход выключен'
    twoFaPassword.value = ''
    await loadProfile()
  }
}
</script>

<template>
  <h1>Профиль</h1>

  <div v-if="session.profile" class="card">
    <p><strong>{{ session.profile.fullName }}</strong><br />
      <span class="muted">Логин: {{ session.profile.login }} · телефон: {{ session.profile.phone }}</span></p>
  </div>

  <div class="grid">
    <form class="card" @submit.prevent="rename">
      <h2>ФИО</h2>
      <label for="fn">Фамилия, имя, отчество</label>
      <input id="fn" v-model="fullName" required minlength="2" maxlength="100" autocomplete="name" />
      <p v-if="n.error.value" class="error">{{ n.error.value }}</p>
      <p v-if="n.notice.value" class="notice">{{ n.notice.value }}</p>
      <div class="actions"><button :disabled="n.busy.value">Сохранить</button></div>
    </form>

    <form class="card" @submit.prevent="changeLogin">
      <h2>Сменить логин</h2>
      <label for="nl">Новый логин</label>
      <input id="nl" v-model="newLogin" required minlength="3" maxlength="32" autocomplete="username" />
      <label for="lp">Текущий пароль</label>
      <input id="lp" v-model="loginPassword" type="password" required autocomplete="current-password" />
      <p v-if="a.error.value" class="error">{{ a.error.value }}</p>
      <p v-if="a.notice.value" class="notice">{{ a.notice.value }}</p>
      <div class="actions"><button :disabled="a.busy.value">Сменить</button></div>
    </form>

    <form class="card" @submit.prevent="changePassword">
      <h2>Сменить пароль</h2>
      <label for="op">Текущий пароль</label>
      <input id="op" v-model="oldPassword" type="password" required autocomplete="current-password" />
      <label for="np">Новый пароль (от 12 символов)</label>
      <input id="np" v-model="newPassword" type="password" required minlength="12" maxlength="128" autocomplete="new-password" />
      <p v-if="b.error.value" class="error">{{ b.error.value }}</p>
      <p v-if="b.notice.value" class="notice">{{ b.notice.value }}</p>
      <div class="actions"><button :disabled="b.busy.value">Сменить</button></div>
    </form>

    <form class="card" @submit.prevent="toggleTwoFactor">
      <h2>Двухфакторный вход</h2>
      <p class="muted">Сейчас: {{ session.profile?.twoFactorEnabled ? 'включён' : 'выключен' }}. При входе потребуется код из SMS.</p>
      <label for="tp">Текущий пароль</label>
      <input id="tp" v-model="twoFaPassword" type="password" required autocomplete="current-password" />
      <p v-if="c.error.value" class="error">{{ c.error.value }}</p>
      <p v-if="c.notice.value" class="notice">{{ c.notice.value }}</p>
      <div class="actions"><button :disabled="c.busy.value">{{ session.profile?.twoFactorEnabled ? 'Выключить' : 'Включить' }}</button></div>
    </form>

    <form class="card danger-zone" @submit.prevent="deleteAccount">
      <h2>Удалить аккаунт</h2>
      <p class="muted">ФИО и номер телефона будут стёрты, войти в аккаунт станет невозможно. История поездок
        сохранится обезличенной. Перед удалением завершите поездку и погасите долг.</p>
      <label for="dp">Текущий пароль</label>
      <input id="dp" v-model="deletePassword" type="password" required autocomplete="current-password" />
      <label class="check"><input id="dc" v-model="deleteConfirmed" type="checkbox" /> Я понимаю, что удаление необратимо</label>
      <p v-if="del.error.value" class="error">{{ del.error.value }}</p>
      <div class="actions"><button class="danger" :disabled="del.busy.value || !deleteConfirmed">Удалить навсегда</button></div>
    </form>
  </div>
</template>
