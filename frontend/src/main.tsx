import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import App from './App.tsx'
import { AuthGate } from './auth/AuthGate.tsx'
import { LOGIN_PATH, takeSignInNotice } from './auth/session.ts'
import { ErrorBoundary } from './components/feedback/ErrorBoundary.tsx'
import { LoginPage } from './pages/LoginPage.tsx'
import './index.css'
import './components/buttons.css'
import './components/print.css'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Root element #root not found.')
}

// The sign-in page is the only page shown without a session; everything else goes through AuthGate.
const page =
  window.location.pathname === LOGIN_PATH ? (
    <LoginPage notice={takeSignInNotice()} />
  ) : (
    <AuthGate>
      <App />
    </AuthGate>
  )

// The last line of defence: a crash anywhere shows a reload message instead of an empty page.
createRoot(root).render(
  <StrictMode>
    <ErrorBoundary scope="app">{page}</ErrorBoundary>
  </StrictMode>,
)
