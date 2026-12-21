import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import { homeOf, loadProfile, session } from './session'
import { onSessionLost } from './api'
import './style.css'

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', redirect: () => homeOf() },
    { path: '/login', component: () => import('./views/LoginView.vue'), meta: { guest: true } },
    { path: '/register', component: () => import('./views/RegisterView.vue'), meta: { guest: true } },
    { path: '/forgot', component: () => import('./views/ForgotView.vue'), meta: { guest: true } },
    { path: '/rent', component: () => import('./views/RentView.vue'), meta: { auth: true, customer: true } },
    { path: '/history', component: () => import('./views/HistoryView.vue'), meta: { auth: true, customer: true } },
    { path: '/profile', component: () => import('./views/ProfileView.vue'), meta: { auth: true } },
    { path: '/admin', component: () => import('./views/AdminView.vue'), meta: { auth: true, admin: true } },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
})

router.beforeEach(async (to) => {
  if (!session.loaded) await loadProfile()
  const signedIn = session.profile !== null
  if (to.meta.auth && !signedIn) return '/login'
  if (to.meta.guest && signedIn) return homeOf()
  // скрытие пункта меню — лишь удобство; настоящая проверка роли выполняется на сервере
  if (to.meta.admin && session.profile?.role !== 'Admin') return homeOf()
  if (to.meta.customer && session.profile?.role !== 'Customer') return homeOf()
})

// сессия умерла на сервере (истекла, отозвана при смене пароля или блокировке) — сразу на экран входа,
// а не «зависшая» страница с данными прошлого пользователя
onSessionLost(() => {
  if (!session.profile) return
  session.profile = null
  router.push('/login')
})

createApp(App).use(router).mount('#app')
