<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { http, money, dateTime, type Rental, type Station, type Vehicle } from '../api'
import { session, loadProfile } from '../session'
import { useAction } from '../form'
import { vehicleStatusLabel } from '../labels'

const vehicles = ref<Vehicle[]>([])
const stations = ref<Station[]>([])
const active = ref<Rental | null>(null)
const topUp = ref(500)
const finishStation = ref('')
const distance = ref<number | null>(null)   // без значения по умолчанию: пользователь вводит фактический путь
const now = ref(Date.now())
const { busy, error, notice, run } = useAction()
let timer: number | undefined

const elapsed = computed(() => {
  if (!active.value) return ''
  const s = Math.max(0, Math.floor((now.value - new Date(active.value.startedAt).getTime()) / 1000))
  return `${Math.floor(s / 60)} мин ${String(s % 60).padStart(2, '0')} с`
})
const freeStations = computed(() => stations.value.filter((s) => s.occupied < s.capacity))

async function load() {
  const [v, s, a] = await Promise.all([
    http.get<Vehicle[]>('/api/vehicles'),
    http.get<Station[]>('/api/stations'),
    session.profile?.role === 'Customer' ? http.get<Rental | null>('/api/rentals/active') : Promise.resolve(null),
    loadProfile(),
  ])
  vehicles.value = v
  stations.value = s
  active.value = a
  if (!finishStation.value && freeStations.value.length) finishStation.value = freeStations.value[0].id
}

const start = (id: string) => run(async () => { await http.post('/api/rentals', { vehicleId: id }); await load() })

const finish = () => run(async () => {
  const r = await http.post<Rental>('/api/rentals/finish', { stationId: finishStation.value, distanceKm: Number(distance.value ?? 0) })
  notice.value = `Поездка завершена. Стоимость: ${money(r.cost)}`
  await load()
})

const pay = () => run(async () => {
  await http.post('/api/wallet/topup', { amount: Number(topUp.value) })
  notice.value = 'Баланс пополнен'
  await load()
})

onMounted(async () => {
  await run(load)
  timer = window.setInterval(() => (now.value = Date.now()), 1000)
})
onUnmounted(() => window.clearInterval(timer))
</script>

<template>
  <h1>Аренда</h1>

  <p v-if="error" class="error">{{ error }}</p>
  <p v-if="notice" class="notice">{{ notice }}</p>

  <div v-if="session.profile?.role === 'Customer'" class="card">
    <div class="row">
      <div class="grow">
        <div class="muted">Баланс</div>
        <div class="balance">{{ money(session.profile.balance) }}</div>
        <div v-if="session.profile.debt" class="error">Задолженность: {{ money(session.profile.debt) }}. Пополните баланс, чтобы арендовать снова.</div>
      </div>
      <form class="row" @submit.prevent="pay">
        <input v-model.number="topUp" type="number" min="1" max="50000" step="1" aria-label="Сумма пополнения" />
        <button :disabled="busy">Пополнить</button>
      </form>
    </div>
    <p class="muted">Платёжный шлюз в проекте заменён заглушкой: деньги не списываются с реальных карт.</p>
  </div>

  <div v-if="active" class="card">
    <h2>Идёт аренда: {{ active.vehicleName }}</h2>
    <p>Тариф: {{ active.tariffName }}<br />Начало: {{ dateTime(active.startedAt) }} · в пути {{ elapsed }}</p>
    <form class="row" @submit.prevent="finish">
      <div class="grow">
        <label for="st">Станция возврата</label>
        <select id="st" v-model="finishStation" required>
          <option v-for="s in freeStations" :key="s.id" :value="s.id">{{ s.name }} (свободно {{ s.capacity - s.occupied }})</option>
        </select>
      </div>
      <div>
        <label for="km">Пройдено, км</label>
        <input id="km" v-model.number="distance" type="number" min="0" max="200" step="0.1" required />
      </div>
      <button :disabled="busy || !finishStation">Завершить</button>
    </form>
  </div>

  <h2>Транспорт</h2>
  <div class="grid">
    <div v-for="v in vehicles" :key="v.id" class="card">
      <div class="row">
        <strong class="grow">{{ v.kind }} <span class="nowrap">{{ v.code }}</span></strong>
        <span :class="['badge', v.status]">{{ vehicleStatusLabel(v.status) }}</span>
      </div>
      <div class="muted">{{ v.model }}<span v-if="v.chargePercent !== null"> · заряд {{ v.chargePercent }}%</span></div>
      <div class="muted">{{ v.stationName ? 'Станция: ' + v.stationName : 'Сейчас в поездке' }}</div>
      <div v-if="session.profile?.role === 'Customer'" class="actions">
        <button :disabled="busy || v.status !== 'Available' || !!active || (v.chargePercent !== null && v.chargePercent < 15)" @click="start(v.id)">Взять</button>
      </div>
    </div>
  </div>
</template>
