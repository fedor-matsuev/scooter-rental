<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { http, type Captcha } from '../api'

// Капча одноразовая: после любой попытки (удачной или нет) родитель вызывает refresh().
const model = defineModel<{ id: string; text: string } | null>({ default: null })
const src = ref('')
const text = ref('')
const failed = ref(false)
let id = ''

async function refresh() {
  failed.value = false
  try {
    const c = await http.get<Captcha>('/api/captcha')
    id = c.id
    src.value = c.image                     // PNG data-URI; CSP разрешает img-src data:
    text.value = ''
    model.value = { id, text: '' }
  } catch {
    failed.value = true
  }
}

watch(text, (t) => {
  model.value = { id, text: t.trim() }
})

defineExpose({ refresh })
onMounted(refresh)
</script>

<template>
  <div class="captcha">
    <label>Введите цифры с картинки</label>
    <img v-if="src" :src="src" alt="Картинка с цифрами" class="captcha-img" />
    <p v-if="failed" class="muted">Не удалось загрузить картинку.</p>
    <div class="row">
      <input v-model="text" class="grow" inputmode="numeric" autocomplete="off" maxlength="5" />
      <button type="button" class="secondary" @click="refresh">Другая картинка</button>
    </div>
  </div>
</template>
