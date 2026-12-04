import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    // 5174 so this app can run alongside TDC Platform (5173).
    port: 5174,
    strictPort: true,
    // Same-origin proxy to the HTTPS API (ImmunoCare.Api "https" launch profile), so the browser sees one
    // address for the app, the API and sign-in, exactly as in production where the API serves the app.
    // The API's Development issuer is http://localhost:5174/, so OIDC discovery points back here.
    proxy: Object.fromEntries(
      ['/api', '/connect', '/.well-known'].map((path) => [
        path,
        { target: 'https://localhost:7396', changeOrigin: true, secure: false },
      ]),
    ),
  },
})
