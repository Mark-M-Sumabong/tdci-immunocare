import { Check, CircleAlert, KeyRound, LoaderCircle, RefreshCw, ShieldCheck, UsersRound } from 'lucide-react'
import { useEffect, useState } from 'react'
import { describeApiError } from '../api/apiError.ts'
import {
  ADMINISTRATION_TIMEOUT_MS,
  getUserRequestingUnits,
  listRequestingUnits,
  setUserActive,
  setUserRequestingUnits,
  setUserRoles,
  setUserTitle,
  unlockUser,
  type PermissionInfo,
  type RequestingUnit,
  type RoleSummary,
  type UserSummary,
} from '../api/administration.ts'
import { useSession } from '../auth/sessionContext.ts'
import { Dialog } from '../components/Dialog.tsx'
import { TextField } from '../components/form/TextField.tsx'
import { FormDialog } from '../components/FormDialog.tsx'
import { Panel } from '../components/Panel.tsx'
import { useAdministration } from '../features/administration/useAdministration.ts'
import './UsersPage.css'

const signInFormat = new Intl.DateTimeFormat('en-US', {
  month: 'short',
  day: 'numeric',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
})

type Pending =
  | { kind: 'roles'; user: UserSummary }
  | { kind: 'teams'; user: UserSummary }
  | { kind: 'title'; user: UserSummary }
  | { kind: 'deactivate'; user: UserSummary }

type Message = { kind: 'success' | 'error'; text: string }

function StatusBadge({ user }: { user: UserSummary }) {
  if (!user.isActive) {
    return <span className="status-badge status-badge--inactive">Inactive</span>
  }
  if (user.isLockedOut) {
    return <span className="status-badge status-badge--locked">Locked</span>
  }
  return <span className="status-badge status-badge--active">Active</span>
}

/** Settings & Administration: the users of the administrator's own client, their roles and access. */
export function UsersPage() {
  const { user: me } = useSession()
  const { state, reload } = useAdministration()
  const [pending, setPending] = useState<Pending | null>(null)
  const [message, setMessage] = useState<Message | null>(null)
  const [saving, setSaving] = useState(false)

  /** Runs a change, then reloads the list; the API's reason is shown when it refuses. */
  const change = async (action: () => Promise<void>, success: string) => {
    setSaving(true)
    setMessage(null)
    try {
      await action()
      setMessage({ kind: 'success', text: success })
      setPending(null)
      reload()
    } catch (error) {
      setMessage({ kind: 'error', text: describeApiError(error, ADMINISTRATION_TIMEOUT_MS) })
      setPending(null)
    } finally {
      setSaving(false)
    }
  }

  const data = state.kind === 'ready' ? state.data : null
  const busy = state.kind === 'loading' || (state.kind === 'ready' && state.reloading)

  return (
    <div className="admin">
      <div className="page-header">
        <div>
          <h1 className="page-header__title">Users &amp; Roles</h1>
          <p className="page-header__subtitle">
            Who can use ImmunoCare at {me.clientName}, and what each role allows.
          </p>
        </div>
        <div className="page-header__tools">
          <button
            type="button"
            className="tool-button"
            aria-label={busy ? 'Reloading users' : 'Reload users'}
            title="Reload"
            onClick={() => {
              setMessage(null)
              reload()
            }}
            disabled={busy}
          >
            <RefreshCw size={16} className={busy ? 'spin' : undefined} aria-hidden="true" />
          </button>
        </div>
      </div>

      <div className="admin__messages">
        {message?.kind === 'success' && (
          <p className="admin__message admin__message--success" role="status">
            <Check size={16} aria-hidden="true" />
            {message.text}
          </p>
        )}
        {message?.kind === 'error' && (
          <p className="admin__message admin__message--error" role="alert">
            <CircleAlert size={16} aria-hidden="true" />
            {message.text}
          </p>
        )}
        {state.kind === 'ready' && state.reloadError && (
          <p className="admin__message admin__message--error" role="alert">
            <CircleAlert size={16} aria-hidden="true" />
            The list could not be reloaded. {state.reloadError}
          </p>
        )}
      </div>

      {state.kind === 'loading' && (
        <p className="admin__state" role="status">
          <LoaderCircle size={18} className="spin" aria-hidden="true" />
          Loading users…
        </p>
      )}
      {state.kind === 'error' && (
        <div className="admin__state admin__state--error" role="alert">
          <CircleAlert size={18} aria-hidden="true" />
          <span>Users could not be loaded. {state.message}</span>
          <button type="button" className="button button--small" onClick={reload}>
            Try again
          </button>
        </div>
      )}

      {data && (
        <>
          <Panel title={`Users (${data.users.length})`} icon={<UsersRound size={18} aria-hidden="true" />}>
            <div className="admin__table-wrap">
              <table className="admin-table">
                <thead>
                  <tr>
                    <th scope="col">User</th>
                    <th scope="col">Roles</th>
                    <th scope="col">Status</th>
                    <th scope="col">Last sign-in</th>
                    <th scope="col">
                      <span className="visually-hidden">Actions</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {data.users.map((user) => {
                    const isMe = user.id === me.userId
                    return (
                      <tr key={user.id} className={user.isActive ? undefined : 'admin-table__row--inactive'}>
                        <td>
                          <span className="admin-table__name">
                            {user.displayName}
                            {isMe && <span className="admin-table__you"> (you)</span>}
                          </span>
                          {user.title && <span className="admin-table__email">{user.title}</span>}
                          <span className="admin-table__email">{user.email}</span>
                        </td>
                        <td>
                          {user.roles.length > 0 ? (
                            <ul className="role-chips">
                              {user.roles.map((role) => (
                                <li key={role.id} className="role-chip">
                                  {role.name}
                                </li>
                              ))}
                            </ul>
                          ) : (
                            <span className="admin-table__none">No role</span>
                          )}
                        </td>
                        <td>
                          <StatusBadge user={user} />
                        </td>
                        <td className="admin-table__date">
                          {user.lastLoginAt ? signInFormat.format(new Date(user.lastLoginAt)) : 'Never'}
                        </td>
                        <td>
                          <div className="admin-table__actions">
                            <button
                              type="button"
                              className="button button--small"
                              onClick={() => setPending({ kind: 'roles', user })}
                              aria-label={`Change roles of ${user.displayName}`}
                            >
                              Change roles
                            </button>
                            <button
                              type="button"
                              className="button button--small"
                              onClick={() => setPending({ kind: 'teams', user })}
                              aria-label={`Change teams of ${user.displayName}`}
                            >
                              Teams
                            </button>
                            <button
                              type="button"
                              className="button button--small"
                              onClick={() => setPending({ kind: 'title', user })}
                              aria-label={`Change job title of ${user.displayName}`}
                            >
                              Job title
                            </button>
                            {user.isActive && user.isLockedOut && (
                              <button
                                type="button"
                                className="button button--small"
                                disabled={saving}
                                onClick={() => void change(() => unlockUser(user.id), `${user.displayName} can sign in again.`)}
                                aria-label={`Unlock ${user.displayName}`}
                              >
                                <KeyRound size={14} aria-hidden="true" />
                                Unlock
                              </button>
                            )}
                            {user.isActive && !isMe && (
                              <button
                                type="button"
                                className="button button--small"
                                onClick={() => setPending({ kind: 'deactivate', user })}
                                aria-label={`Deactivate ${user.displayName}`}
                              >
                                Deactivate
                              </button>
                            )}
                            {!user.isActive && (
                              <button
                                type="button"
                                className="button button--small"
                                disabled={saving}
                                onClick={() =>
                                  void change(() => setUserActive(user.id, true), `${user.displayName} is active again and can sign in.`)
                                }
                                aria-label={`Reactivate ${user.displayName}`}
                              >
                                Reactivate
                              </button>
                            )}
                          </div>
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
            <p className="admin__note">
              New users are created by your ImmunoCare support team for now. Role changes take effect for the user within 15
              minutes, or straight away when they sign in again.
            </p>
          </Panel>

          <RoleMatrix roles={data.roles} permissions={data.permissions} />
        </>
      )}

      {pending?.kind === 'roles' && data && (
        <RolesDialog
          user={pending.user}
          roles={data.roles}
          saving={saving}
          onCancel={() => setPending(null)}
          onSave={(roleIds) =>
            void change(() => setUserRoles(pending.user.id, roleIds), `Roles of ${pending.user.displayName} saved.`)
          }
        />
      )}

      {pending?.kind === 'teams' && (
        <TeamsDialog
          user={pending.user}
          saving={saving}
          onCancel={() => setPending(null)}
          onSave={(unitIds) =>
            void change(() => setUserRequestingUnits(pending.user.id, unitIds), `Teams of ${pending.user.displayName} saved.`)
          }
        />
      )}

      {pending?.kind === 'title' && (
        <TitleDialog
          user={pending.user}
          saving={saving}
          onCancel={() => setPending(null)}
          onSave={(title) => void change(() => setUserTitle(pending.user.id, title), `Job title of ${pending.user.displayName} saved.`)}
        />
      )}

      {pending?.kind === 'deactivate' && (
        <Dialog
          title={`Deactivate ${pending.user.displayName}?`}
          onClose={() => setPending(null)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setPending(null)}>
                Cancel
              </button>
              <button
                type="button"
                className="button button--danger"
                disabled={saving}
                onClick={() =>
                  void change(
                    () => setUserActive(pending.user.id, false),
                    `${pending.user.displayName} is deactivated and signed out everywhere.`,
                  )
                }
              >
                Deactivate
              </button>
            </>
          }
        >
          <p className="dialog-text">
            {pending.user.displayName} ({pending.user.email}) will no longer be able to sign in. Every open session ends within
            15 minutes. Their records and history are kept, and you can reactivate the account later.
          </p>
        </Dialog>
      )}
    </div>
  )
}

type RolesDialogProps = {
  user: UserSummary
  roles: RoleSummary[]
  saving: boolean
  onCancel: () => void
  onSave: (roleIds: number[]) => void
}

function RolesDialog({ user, roles, saving, onCancel, onSave }: RolesDialogProps) {
  const [selected, setSelected] = useState(() => new Set(user.roles.map((r) => r.id)))

  const toggle = (id: number) =>
    setSelected((previous) => {
      const next = new Set(previous)
      if (next.has(id)) {
        next.delete(id)
      } else {
        next.add(id)
      }
      return next
    })

  return (
    <Dialog
      title={`Roles of ${user.displayName}`}
      onClose={onCancel}
      actions={
        <>
          <button type="button" className="button" onClick={onCancel}>
            Cancel
          </button>
          <button type="button" className="button button--primary" disabled={saving} onClick={() => onSave([...selected])}>
            Save roles
          </button>
        </>
      }
    >
      <fieldset className="role-options">
        <legend className="dialog-text">
          A user gets every permission of every role they hold.
          {selected.size === 0 && <strong> Without a role, {user.displayName} can open no page.</strong>}
        </legend>
        {roles.map((role) => (
          <label key={role.id} className="role-option">
            <input type="checkbox" checked={selected.has(role.id)} onChange={() => toggle(role.id)} />
            <span>
              <span className="role-option__name">{role.name}</span>
              <span className="role-option__description">{role.description}</span>
            </span>
          </label>
        ))}
      </fieldset>
    </Dialog>
  )
}

type TitleDialogProps = {
  user: UserSummary
  saving: boolean
  onCancel: () => void
  onSave: (title: string | null) => void
}

/** Printed under the user's approvals on official documents (crew-medical-records.md, E6). */
function TitleDialog({ user, saving, onCancel, onSave }: TitleDialogProps) {
  const [title, setTitle] = useState(user.title ?? '')
  return (
    <FormDialog
      title={`Job title of ${user.displayName}`}
      description="Printed under their approval on deployment clearances. Without one, they can’t be chosen to approve them. Documents already issued keep the title they had."
      submitLabel="Save job title"
      cancelLabel="Cancel"
      busy={saving}
      onClose={onCancel}
      onSubmit={() => onSave(title.trim() || null)}
    >
      <TextField id="jobTitle" label="Job title" maxLength={100} placeholder="Company Medical Officer" disabled={saving} value={title} onChange={setTitle} />
    </FormDialog>
  )
}

type TeamsDialogProps = {
  user: UserSummary
  saving: boolean
  onCancel: () => void
  onSave: (unitIds: number[]) => void
}

type TeamsLoad =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'ready'; units: RequestingUnit[] }

/** The requesting units whose requests the user sees under Team Requests (medical-request-tracking.md, T-4). */
function TeamsDialog({ user, saving, onCancel, onSave }: TeamsDialogProps) {
  const [load, setLoad] = useState<TeamsLoad>({ kind: 'loading' })
  const [selected, setSelected] = useState<ReadonlySet<number>>(new Set())

  useEffect(() => {
    const controller = new AbortController()
    Promise.all([listRequestingUnits(controller.signal), getUserRequestingUnits(user.id, controller.signal)]).then(
      ([units, mine]) => {
        if (!controller.signal.aborted) {
          setSelected(new Set(mine))
          // An inactive unit is only offered to a user already in it, so it can be taken away.
          setLoad({ kind: 'ready', units: units.filter((unit) => unit.isActive || mine.includes(unit.id)) })
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLoad({ kind: 'error', message: describeApiError(error, ADMINISTRATION_TIMEOUT_MS) })
        }
      },
    )
    return () => controller.abort()
  }, [user.id])

  const toggle = (id: number, checked: boolean) =>
    setSelected((previous) => (checked ? new Set([...previous, id]) : new Set([...previous].filter((other) => other !== id))))

  return (
    <Dialog
      title={`Teams of ${user.displayName}`}
      onClose={onCancel}
      actions={
        <>
          <button type="button" className="button" onClick={onCancel}>
            Cancel
          </button>
          <button
            type="button"
            className="button button--primary"
            disabled={saving || load.kind !== 'ready'}
            onClick={() => onSave([...selected])}
          >
            Save teams
          </button>
        </>
      }
    >
      {load.kind === 'loading' && (
        <p className="dialog-text" role="status">
          Loading teams…
        </p>
      )}
      {load.kind === 'error' && (
        <p className="dialog-text" role="alert">
          The teams could not be loaded. {load.message}
        </p>
      )}
      {load.kind === 'ready' && (
        <fieldset className="role-options">
          <legend className="dialog-text">
            Under Team Requests, a user whose role allows it sees the requests raised for these units.
            {selected.size === 0 && <strong> Without a unit, that list is empty.</strong>}
          </legend>
          {load.units.map((unit) => (
            <label key={unit.id} className="role-option">
              <input type="checkbox" checked={selected.has(unit.id)} onChange={(event) => toggle(unit.id, event.target.checked)} />
              <span>
                <span className="role-option__name">{unit.name}</span>
                <span className="role-option__description">{unit.isActive ? unit.code : `${unit.code} · Inactive`}</span>
              </span>
            </label>
          ))}
        </fieldset>
      )}
    </Dialog>
  )
}

/** What each role allows: permissions down the side (grouped by module), roles across the top. */
function RoleMatrix({ roles, permissions }: { roles: RoleSummary[]; permissions: PermissionInfo[] }) {
  return (
    <Panel title="What each role allows" icon={<ShieldCheck size={18} aria-hidden="true" />}>
      <div className="admin__table-wrap">
        <table className="admin-table role-matrix">
          <thead>
            <tr>
              <th scope="col">Module</th>
              <th scope="col">Permission</th>
              {roles.map((role) => (
                <th key={role.id} scope="col" className="role-matrix__role" title={role.description}>
                  {role.name}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {permissions.map((permission, index) => {
              const firstOfModule = index === 0 || permissions[index - 1].module !== permission.module
              return (
                <tr key={permission.code} className={firstOfModule ? 'role-matrix__module-start' : undefined}>
                  <td className="role-matrix__module">{firstOfModule ? permission.module : ''}</td>
                  <td>{permission.description}</td>
                  {roles.map((role) => {
                    const granted = role.permissions.includes(permission.code)
                    return (
                      <td key={role.id} className="role-matrix__cell">
                        {granted ? (
                          <Check size={16} className="role-matrix__yes" role="img" aria-label="Yes" />
                        ) : (
                          <span className="visually-hidden">No</span>
                        )}
                      </td>
                    )
                  })}
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </Panel>
  )
}
