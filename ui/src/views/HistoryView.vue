<script setup lang="ts">
import { splitCodes } from '../labels'
import { onMounted, ref } from 'vue'
import { http, money, dateTime, type Rental } from '../api'
import { useAction } from '../form'

const rentals = ref<Rental[]>([])
const { error, run } = useAction()
onMounted(() => run(async () => { rentals.value = await http.get<Rental[]>('/api/rentals') }))
</script>

<template>
  <h1>Мои поездки</h1>
  <p v-if="error" class="error">{{ error }}</p>
  <div class="card">
    <p v-if="!rentals.length" class="muted">Поездок пока нет.</p>
    <table v-else>
      <thead><tr><th>Транспорт</th><th>Начало</th><th>Конец</th><th>Км</th><th>Тариф</th><th>Стоимость</th></tr></thead>
      <tbody>
        <tr v-for="r in rentals" :key="r.id">
          <td><span v-for="(part, i) in splitCodes(r.vehicleName)" :key="i" :class="{ nowrap: part.code }">{{ part.text }}</span></td>
          <td>{{ dateTime(r.startedAt) }}</td>
          <td>{{ r.finishedAt ? dateTime(r.finishedAt) : 'идёт' }}</td>
          <td>{{ r.distanceKm ?? '—' }}</td>
          <td>{{ r.tariffName }}</td>
          <td>{{ money(r.cost) }}</td>
        </tr>
      </tbody>
    </table>
  </div>
</template>
