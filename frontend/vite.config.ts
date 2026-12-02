import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    // 5174 so this app can run alongside TDC Platform (5173).
    port: 5174,
    strictPort: true,
    proxy: {
      // Same-origin proxy to the HTTPS API (ImmunoCare.Api "https" launch profile).
      '/api': {
        target: 'https://localhost:7396',
        changeOrigin: true,
        secure: false,
      },
    },
  },
})
