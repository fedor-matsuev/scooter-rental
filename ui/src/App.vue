<script setup lang="ts">
import { useRouter } from 'vue-router'
import { session, logout } from './session'

const router = useRouter()
async function onLogout() {
  await logout()                   // ошибки сети/401 logout() поглощает сам: выйти нужно в любом случае
  await router.push('/login')
}
</script>

<template>
  <header class="top">
    <span class="brand">🛴 Прокат самокатов и велосипедов</span>
    <nav v-if="session.profile">
      <!-- у администратора нет клиентского профиля с балансом: пункты аренды ему не показываются -->
      <template v-if="session.profile.role === 'Customer'">
        <router-link to="/rent">Аренда</router-link>
        <router-link to="/history">Поездки</router-link>
      </template>
      <router-link v-else to="/admin">Администрирование</router-link>
      <router-link to="/profile">Профиль</router-link>
    </nav>
    <span v-if="session.profile" class="muted">{{ session.profile.login }}</span>
    <button v-if="session.profile" class="secondary" @click="onLogout">Выйти</button>
  </header>
  <main>
    <router-view />
  </main>
</template>
