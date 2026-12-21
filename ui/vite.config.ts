import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// Сборка кладётся прямо в wwwroot API: интерфейс и API живут на одном origin (https://localhost:7080),
// поэтому не нужен CORS, а cookie с префиксом __Host- работает без исключений.
export default defineConfig({
  plugins: [vue()],
  build: {
    outDir: '../src/ScooterRental.Api/wwwroot',
    emptyOutDir: true,
  },
  // Режим разработки с горячей перезагрузкой: http://localhost:5173, запросы /api идут на API.
  server: {
    host: 'localhost',
    port: 5173,
    proxy: {
      '/api': { target: 'https://localhost:7080', secure: false },
    },
  },
})
