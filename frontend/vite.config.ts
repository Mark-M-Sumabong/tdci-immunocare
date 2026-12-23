import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  build: {
    rolldownOptions: {
      output: {
        // The libraries get chunks of their own (IM-234): the app's main bundle stays under the 500 kB warning, and a
        // release that changes only our code leaves these files, and the browser's copy of them, unchanged.
        codeSplitting: {
          groups: [
            { name: 'vendor-react', test: /[\\/]node_modules[\\/](react|react-dom|scheduler)[\\/]/, priority: 30 },
            { name: 'vendor-auth', test: /[\\/]node_modules[\\/](oidc-client-ts|jwt-decode)[\\/]/, priority: 20 },
            { name: 'vendor', test: /[\\/]node_modules[\\/]/, priority: 10 },
          ],
        },
      },
    },
  },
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
