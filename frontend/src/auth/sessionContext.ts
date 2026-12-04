import { createContext, useContext } from 'react'
import type { CurrentUser } from '../api/currentUser.ts'

export type Session = {
  user: CurrentUser
  /** Clears the screen, then signs out on the server and shows the sign-in page. */
  signOut: () => void
}

export const SessionContext = createContext<Session | null>(null)

/** The signed-in session. Only valid inside the app, which AuthGate renders after sign-in. */
export function useSession(): Session {
  const session = useContext(SessionContext)
  if (!session) {
    throw new Error('useSession() is used outside AuthGate.')
  }
  return session
}
