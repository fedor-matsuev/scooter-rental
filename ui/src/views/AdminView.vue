<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { http, money, dateTime, type AccountRow, type AuditRow, type RevenueRow, type Station, type Vehicle } from '../api'
import { useAction } from '../form'
import { vehicleStatusLabel, roleLabel, accountStatusLabel, auditActionLabel, isAlarming } from '../labels'

type Tab = 'fleet' | 'users' | 'revenue' | 'audit'
const tab = ref<Tab>('fleet')
const stations = ref<Station[]>([])
const vehicles = ref<Vehicle[]>([])
const accounts = ref<AccountRow[]>([])
const revenue = ref<RevenueRow[]>([])
const audit = ref<AuditRow[]>([])
const st = ref({ name: '', capacity: 10 })
const veh = ref({ kind: 'ElectricScooter', code: '', model: '', stationId: '', gears: 21 })
const { busy, error, notice, run } = useAction()

async function load() {
  stations.value = await http.get<Station[]>('/api/stations')
  vehicles.value = await http.get<Vehicle[]>('/api/vehicles')
  if (!veh.value.stationId && stations.value.length) veh.value.stationId = stations.value[0].id
  if (tab.value === 'users') accounts.value = await http.get<AccountRow[]>('/api/admin/accounts')
  if (tab.value === 'revenue') revenue.value = await http.get<RevenueRow[]>('/api/admin/revenue')
  if (tab.value === 'audit') audit.value = await http.get<AuditRow[]>('/api/admin/audit?count=100')
}

const open = (t: Tab) => { tab.value = t; return run(load) }
const addStation = () => run(async () => { await http.post('/api/admin/stations', { name: st.value.name, capacity: Number(st.value.capacity) }); st.value.name = ''; await load() })
const addVehicle = () => run(async () => { await http.post('/api/admin/vehicles', { ...veh.value, gears: Number(veh.value.gears) }); veh.value.code = ''; await load() })
const act = (id: string, what: 'maintenance' | 'service-done' | 'recharge') => run(async () => { await http.post(`/api/admin/vehicles/${id}/${what}`); await load() })
const block = (id: string, blocked: boolean) => run(async () => { await http.post(`/api/admin/accounts/${id}/block`, { blocked }); await load() })

onMounted(() => run(load))
</script>

<template>
  <h1>Администрирование</h1>
  <div class="tabs">
    <button :class="{ on: tab === 'fleet' }" @click="open('fleet')">Парк и станции</button>
    <button :class="{ on: tab === 'users' }" @click="open('users')">Пользователи</button>
    <button :class="{ on: tab === 'revenue' }" @click="open('revenue')">Выручка</button>
    <button :class="{ on: tab === 'audit' }" @click="open('audit')">Журнал событий</button>
  </div>
  <p v-if="error" class="error">{{ error }}</p>
  <p v-if="notice" class="notice">{{ notice }}</p>

  <template v-if="tab === 'fleet'">
    <div class="grid">
      <form class="card" @submit.prevent="addStation">
        <h2>Новая станция</h2>
        <label for="sn">Название</label><input id="sn" v-model="st.name" required maxlength="80" />
        <label for="sc">Вместимость</label><input id="sc" v-model.number="st.capacity" type="number" min="1" max="200" required />
        <div class="actions"><button :disabled="busy">Добавить</button></div>
      </form>
      <form class="card" @submit.prevent="addVehicle">
        <h2>Новый транспорт</h2>
        <label for="vk">Вид</label>
        <select id="vk" v-model="veh.kind"><option value="ElectricScooter">Электросамокат</option><option value="Bicycle">Велосипед</option></select>
        <label for="vc">Инвентарный номер</label><input id="vc" v-model="veh.code" required maxlength="20" />
        <label for="vm">Модель</label><input id="vm" v-model="veh.model" required maxlength="60" />
        <label for="vs">Станция</label>
        <select id="vs" v-model="veh.stationId" required><option v-for="s in stations" :key="s.id" :value="s.id">{{ s.name }} ({{ s.occupied }}/{{ s.capacity }})</option></select>
        <template v-if="veh.kind === 'Bicycle'"><label for="vg">Передач</label><input id="vg" v-model.number="veh.gears" type="number" min="1" max="30" /></template>
        <div class="actions"><button :disabled="busy || !veh.stationId">Добавить</button></div>
      </form>
    </div>

    <div class="card">
      <h2>Станции</h2>
      <table>
        <thead><tr><th>Название</th><th>Занято</th><th>Вместимость</th></tr></thead>
        <tbody><tr v-for="s in stations" :key="s.id"><td>{{ s.name }}</td><td>{{ s.occupied }}</td><td>{{ s.capacity }}</td></tr></tbody>
      </table>
    </div>

    <div class="card">
      <h2>Транспорт</h2>
      <table>
        <thead><tr><th>Номер</th><th>Вид</th><th>Модель</th><th>Статус</th><th>Заряд</th><th>Станция</th><th></th></tr></thead>
        <tbody>
          <tr v-for="v in vehicles" :key="v.id">
            <td>{{ v.code }}</td><td>{{ v.kind }}</td><td>{{ v.model }}</td>
            <td><span :class="['badge', v.status]">{{ vehicleStatusLabel(v.status) }}</span></td>
            <td>{{ v.chargePercent === null ? '—' : v.chargePercent + '%' }}</td>
            <td>{{ v.stationName ?? 'в поездке' }}</td>
            <td class="row">
              <button v-if="v.status === 'Available'" class="secondary" :disabled="busy" @click="act(v.id, 'maintenance')">На обслуживание</button>
              <button v-if="v.status === 'Maintenance'" class="secondary" :disabled="busy" @click="act(v.id, 'service-done')">Вернуть на линию</button>
              <button v-if="v.chargePercent !== null && v.status !== 'Rented'" class="secondary" :disabled="busy" @click="act(v.id, 'recharge')">Зарядить</button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </template>

  <div v-if="tab === 'users'" class="card">
    <h2>Пользователи</h2>
    <table>
      <thead><tr><th>ФИО</th><th>Логин</th><th>Телефон</th><th>Роль</th><th>Статус</th><th></th></tr></thead>
      <tbody>
        <tr v-for="a in accounts" :key="a.id">
          <td>{{ a.fullName }}</td><td>{{ a.login }}</td><td>{{ a.phone }}</td><td>{{ roleLabel(a.role) }}</td>
          <td><span :class="['badge', a.status]">{{ accountStatusLabel(a.status) }}</span></td>
          <td>
            <button v-if="a.role !== 'Admin' && a.status === 'Active'" class="danger" :disabled="busy" @click="block(a.id, true)">Заблокировать</button>
            <button v-if="a.status === 'Blocked'" class="secondary" :disabled="busy" @click="block(a.id, false)">Разблокировать</button>
          </td>
        </tr>
      </tbody>
    </table>
  </div>

  <div v-if="tab === 'revenue'" class="card">
    <h2>Выручка по видам транспорта</h2>
    <p v-if="!revenue.length" class="muted">Завершённых поездок пока нет.</p>
    <table v-else>
      <thead><tr><th>Вид</th><th>Поездок</th><th>Выручка</th></tr></thead>
      <tbody><tr v-for="r in revenue" :key="r.kind"><td>{{ r.kind }}</td><td>{{ r.rides }}</td><td>{{ money(r.revenue) }}</td></tr></tbody>
    </table>
  </div>

  <div v-if="tab === 'audit'" class="card">
    <h2>Журнал событий безопасности</h2>
    <p class="muted">Пароли, коды и токены в журнал не попадают.</p>
    <table>
      <thead><tr><th>Время</th><th>Пользователь</th><th>Событие</th><th>Подробности</th></tr></thead>
      <tbody>
        <tr v-for="(e, i) in audit" :key="i" :class="{ alarm: isAlarming(e.action) }">
          <td class="nowrap">{{ dateTime(e.at) }}</td>
          <td>{{ e.login ?? '—' }}</td>
          <td>{{ auditActionLabel(e.action) }}</td>
          <td class="muted">{{ e.details }}</td>
        </tr>
      </tbody>
    </table>
  </div>
</template>
