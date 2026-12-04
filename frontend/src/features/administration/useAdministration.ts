import { useEffect, useState } from 'react'
import { describeApiError } from '../../api/apiError.ts'
import {
  ADMINISTRATION_TIMEOUT_MS,
  listPermissions,
  listRoles,
  listUsers,
  type PermissionInfo,
  type RoleSummary,
  type UserSummary,
} from '../../api/administration.ts'

export type AdministrationData = {
  users: UserSummary[]
  roles: RoleSummary[]
  permissions: PermissionInfo[]
}

export type AdministrationState =
  | { kind: 'loading' }
  /** Loaded. A reload keeps the data on screen; a failed reload keeps it and sets reloadError. */
  | { kind: 'ready'; data: AdministrationData; reloading: boolean; reloadError: string | null }
  | { kind: 'error'; message: string }

/** Loads the client's users, roles and the permission list; reload() after every change. */
export function useAdministration(): { state: AdministrationState; reload: () => void } {
  const [state, setState] = useState<AdministrationState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller

    Promise.all([listUsers(signal), listRoles(signal), listPermissions(signal)]).then(
      ([users, roles, permissions]) => setState({ kind: 'ready', data: { users, roles, permissions }, reloading: false, reloadError: null }),
      (error: unknown) => {
        if (signal.aborted) {
          return
        }
        const message = describeApiError(error, ADMINISTRATION_TIMEOUT_MS)
        setState((previous) =>
          previous.kind === 'ready' ? { ...previous, reloading: false, reloadError: message } : { kind: 'error', message },
        )
      },
    )

    return () => controller.abort()
  }, [attempt])

  const reload = () => {
    setState((previous) => (previous.kind === 'ready' ? { ...previous, reloading: true, reloadError: null } : { kind: 'loading' }))
    setAttempt((value) => value + 1)
  }

  return { state, reload }
}
