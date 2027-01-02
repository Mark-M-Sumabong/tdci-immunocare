import { CircleAlert, History, LoaderCircle, RefreshCw, Search, ShieldCheck, X } from 'lucide-react'
import { useEffect, useId, useState, type ReactNode } from 'react'
import { describeApiError } from '../api/apiError.ts'
import {
  AUDIT_TIMEOUT_MS,
  findPeople,
  listAccess,
  listChanges,
  type AccessEntry,
  type AccessFilter,
  type ChangeEntry,
  type ChangeFilter,
  type ColumnChange,
  type PersonMatch,
} from '../api/audit.ts'
import { useSession } from '../auth/sessionContext.ts'
import { Panel } from '../components/Panel.tsx'
import { useAuditLog, type AuditLogState } from '../features/audit/useAuditLog.ts'
import './UsersPage.css'
import './AuditPage.css'

const timestampFormat = new Intl.DateTimeFormat('en-US', {
  month: 'short',
  day: 'numeric',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
})

/** Access events as the backend stores them (AccessEvents.cs), with a label for the screen. */
const EVENT_LABELS: Record<string, string> = {
  'sign-in.succeeded': 'Signed in',
  'sign-in.failed': 'Sign-in failed',
  'sign-in.refused': 'Sign-in refused',
  'account.locked': 'Account locked',
  'sign-out': 'Signed out',
  'dashboard.viewed': 'Viewed the dashboard',
  'users.viewed': 'Viewed the user list',
  'audit.viewed': 'Read the audit log',
  'access.denied': 'Was refused access',
  'crew.searched': 'Searched crew',
  'medical-request.viewed': 'Opened a medical request',
  'medical-request.attachment-viewed': 'Viewed a request attachment',
  'medical-request.attachment-downloaded': 'Downloaded a request attachment',
  'medical-requests.listed': 'Viewed a request list',
  'medical-requests.exported': 'Exported a request list',
  'crew-records.listed': 'Viewed the crew medical records list',
  'crew-record.viewed': "Viewed a crew member's record status",
  'crew-record.clinical-viewed': "Viewed a crew member's medical record",
  'crew-record.file-viewed': "Viewed a crew record's file",
  'crew-record.file-downloaded': "Downloaded a crew record's file",
  'crew-records.exported': 'Exported the crew medical records list',
  'crew-records.report-exported': 'Exported the medical record compliance report',
  'compliance-report.exported': 'Exported the compliance report',
  'compliance-report.shared': 'Shared the compliance report',
  'crew-record.summary-generated': "Generated a crew member's medical summary",
  'crew-record.refused': 'Was refused a crew record action',
  'record-update.viewed': 'Viewed a crew record update',
  'medical-summary.previewed': "Previewed a crew member's medical summary",
  'medical-summary.generated': 'Generated a medical summary',
  'medical-summary.viewed': 'Viewed a medical summary',
  'medical-summary.downloaded': 'Downloaded a medical summary',
  'medical-summary.shared': 'Shared a medical summary',
  'workforce.listed': 'Viewed the workforce readiness list',
  'workforce.crew-viewed': "Viewed a crew member's readiness",
  'workforce.request-started': 'Started a medical request from workforce readiness',
  'workforce.exported': 'Exported the workforce readiness list',
  'reports.viewed': 'Viewed a report',
  'reports.exported': 'Exported a report',
  'peme.certificates-listed': 'Viewed the certificate list',
  'peme.requests-listed': 'Viewed the PEME list',
  'peme.crew-viewed': "Viewed a crew member's certificates",
  'peme.request-started': 'Started a medical request from a certificate',
  'peme.certificates-exported': 'Exported the certificate list',
  'peme.requests-exported': 'Exported the PEME list',
  'clinics.viewed': 'Viewed a clinic',
  'clinics.appointments-listed': "Viewed a clinic's appointments",
  'clinics.exported': 'Exported the clinic directory',
  'approvals.bulk-decided': 'Decided several requests at once',
  'medical-request.submit-refused': 'Was refused a request submission',
  'medical-request.schedule-refused': 'Was refused a schedule change',
  'medical-request.document-uploaded': 'Uploaded a request document',
  'medical-request.examination-refused': 'Was refused an examination update',
  'medical-request.clinical-document-refused': 'Was refused a clinical document',
  'medical-request.clinical-results-read': 'Viewed clinical results',
  'medical-request.cost-viewed': 'Viewed request costs',
  'medical-request.results-refused': 'Was refused a results change',
  'medical-request.closed-change-refused': 'Was refused a change to a closed request',
  'medical-request.finalize-refused': 'Was refused finalizing a request',
}

/** Tables in the change history (entity types), with a label for the screen. */
const RECORD_LABELS: Record<string, string> = {
  Users: 'User',
  UserRoles: 'Role assignment',
  Roles: 'Role',
  RolePermissions: 'Role permission',
  CrewMembers: 'Crew member',
  Clinics: 'Clinic',
  MedicalRequests: 'Medical request',
  MedicalRequestAttachments: 'Medical request attachment',
  MedicalRequestDetailEdits: 'Medical request edit',
  CancelReasons: 'Cancel reason',
  Appointments: 'Appointment',
  MedicalCases: 'Medical case',
  MedicalCertificates: 'Medical certificate',
  ReadinessSnapshots: 'Readiness snapshot',
  Clients: 'Client',
}

const ACTION_LABELS: Record<ChangeEntry['action'], string> = { Insert: 'Added', Update: 'Changed', Delete: 'Removed' }

const eventLabel = (event: string) => EVENT_LABELS[event] ?? event
const recordLabel = (type: string) => RECORD_LABELS[type] ?? type

/** "PasswordHash" → "Password hash" */
function columnLabel(column: string): string {
  const words = column.replace(/([a-z0-9])([A-Z])/g, '$1 $2').toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

function formatValue(value: unknown): string {
  if (value === null || value === undefined || value === '') return '(empty)'
  if (value === true) return 'Yes'
  if (value === false) return 'No'
  if (typeof value === 'string' || typeof value === 'number') return String(value)
  return JSON.stringify(value)
}

/** "2026-12-04" (a date field) → the start of that day on this computer, as an ISO timestamp. */
function startOfDay(isoDate: string, addDays = 0): string {
  const [year, month, day] = isoDate.split('-').map(Number)
  return new Date(year, month - 1, day + addDays).toISOString()
}

type Tab = 'changes' | 'access'
type Named = { id: number; name: string }

type Filters = {
  /** Who did it (both tabs). */
  user: Named | null
  /** Access log: whose records were seen. */
  subject: (Named & { type: string }) | null
  /** Change history: one record. */
  record: (Named & { type: string }) | null
  /** Change history: one kind of record. */
  recordType: string
  /** Access log: one event. */
  event: string
  /** Dates from the date fields ("2026-12-04"); `to` includes the whole day. */
  fromDate: string
  toDate: string
}

const NO_FILTERS: Filters = { user: null, subject: null, record: null, recordType: '', event: '', fromDate: '', toDate: '' }

function changeFilter(f: Filters): ChangeFilter {
  return {
    userId: f.user?.id,
    entityType: f.record?.type ?? (f.recordType || undefined),
    entityId: f.record?.id,
    from: f.fromDate ? startOfDay(f.fromDate) : undefined,
    to: f.toDate ? startOfDay(f.toDate, 1) : undefined,
  }
}

function accessFilter(f: Filters): AccessFilter {
  return {
    userId: f.user?.id,
    subjectType: f.subject?.type,
    subjectId: f.subject?.id,
    event: f.event || undefined,
    from: f.fromDate ? startOfDay(f.fromDate) : undefined,
    to: f.toDate ? startOfDay(f.toDate, 1) : undefined,
  }
}

/** Settings & Administration → Audit Log: the client's change history and access log, read-only. */
export function AuditPage() {
  const { user: me } = useSession()
  const [tab, setTab] = useState<Tab>('access')
  const [filters, setFilters] = useState<Filters>(NO_FILTERS)
  const tabsId = useId()

  const changeQuery = changeFilter(filters)
  const accessQuery = accessFilter(filters)
  const changes = useAuditLog<ChangeEntry>(
    (before, signal) => listChanges(changeQuery, before, signal),
    tab === 'changes' ? JSON.stringify(changeQuery) : null,
  )
  const access = useAuditLog<AccessEntry>(
    (before, signal) => listAccess(accessQuery, before, signal),
    tab === 'access' ? JSON.stringify(accessQuery) : null,
  )
  const active = tab === 'changes' ? changes : access
  const busy = active.state.kind === 'loading'

  const update = (patch: Partial<Filters>) => setFilters((previous) => ({ ...previous, ...patch }))

  /** A person picked in the search: who did it (a user), or whose data (a crew member). */
  const pickPerson = (person: PersonMatch) => {
    const named = { id: person.id, name: person.name }
    if (person.type === 'User') update({ user: named })
    else if (tab === 'access') update({ subject: { ...named, type: 'CrewMember' } })
    else update({ record: { ...named, type: 'CrewMembers' } })
  }

  const hasFilters =
    filters.user !== null ||
    (tab === 'access' ? filters.subject !== null || filters.event !== '' : filters.record !== null || filters.recordType !== '') ||
    filters.fromDate !== '' ||
    filters.toDate !== ''

  return (
    <div className="admin audit">
      <div className="page-header">
        <div>
          <h1 className="page-header__title">Audit Log</h1>
          <p className="page-header__subtitle">
            Who changed what, and who saw which records, at {me.clientName}. Entries can't be changed or deleted, and reading
            them is recorded too.
          </p>
        </div>
        <div className="page-header__tools">
          <button
            type="button"
            className="tool-button"
            aria-label={busy ? 'Reloading the log' : 'Reload the log'}
            title="Reload"
            onClick={active.reload}
            disabled={busy}
          >
            <RefreshCw size={16} className={busy ? 'spin' : undefined} aria-hidden="true" />
          </button>
        </div>
      </div>

      <div className="audit__tabs" role="tablist" aria-label="Log">
        {(
          [
            ['access', 'Access log', ShieldCheck],
            ['changes', 'Change history', History],
          ] as const
        ).map(([key, label, Icon]) => (
          <button
            key={key}
            type="button"
            role="tab"
            id={`${tabsId}-${key}`}
            aria-selected={tab === key}
            aria-controls={`${tabsId}-panel`}
            className={`audit__tab${tab === key ? ' audit__tab--active' : ''}`}
            onClick={() => setTab(key)}
          >
            <Icon size={16} aria-hidden="true" />
            {label}
          </button>
        ))}
      </div>

      <div role="tabpanel" id={`${tabsId}-panel`} aria-labelledby={`${tabsId}-${tab}`} className="audit__panel">
        <section className="audit-filters" aria-label="Filters">
          <PersonSearch
            label="User or crew member"
            hint={tab === 'access' ? 'A user: what they did. A crew member: who saw them.' : 'A user: what they changed. A crew member: changes to their record.'}
            onPick={pickPerson}
          />
          {tab === 'access' ? (
            <label className="audit-field">
              <span className="audit-field__label">Event</span>
              <select value={filters.event} onChange={(e) => update({ event: e.target.value })}>
                <option value="">All events</option>
                {Object.entries(EVENT_LABELS).map(([code, label]) => (
                  <option key={code} value={code}>
                    {label}
                  </option>
                ))}
              </select>
            </label>
          ) : (
            <label className="audit-field">
              <span className="audit-field__label">Record type</span>
              <select
                value={filters.record?.type ?? filters.recordType}
                disabled={filters.record !== null}
                onChange={(e) => update({ recordType: e.target.value })}
              >
                <option value="">All records</option>
                {Object.entries(RECORD_LABELS).map(([table, label]) => (
                  <option key={table} value={table}>
                    {label}
                  </option>
                ))}
              </select>
            </label>
          )}
          <label className="audit-field">
            <span className="audit-field__label">From</span>
            <input type="date" value={filters.fromDate} max={filters.toDate || undefined} onChange={(e) => update({ fromDate: e.target.value })} />
          </label>
          <label className="audit-field">
            <span className="audit-field__label">To</span>
            <input type="date" value={filters.toDate} min={filters.fromDate || undefined} onChange={(e) => update({ toDate: e.target.value })} />
          </label>
        </section>

        {hasFilters && (
          <div className="audit-chips" aria-label="Active filters">
            {filters.user && (
              <FilterChip
                text={tab === 'access' ? `By ${filters.user.name}` : `Changed by ${filters.user.name}`}
                onRemove={() => update({ user: null })}
              />
            )}
            {tab === 'access' && filters.subject && (
              <FilterChip
                text={`${filters.subject.type === 'CrewMember' ? 'Who saw' : 'Who saw user'} ${filters.subject.name}`}
                onRemove={() => update({ subject: null })}
              />
            )}
            {tab === 'changes' && filters.record && (
              <FilterChip text={`${recordLabel(filters.record.type)}: ${filters.record.name}`} onRemove={() => update({ record: null })} />
            )}
            <button type="button" className="button button--small" onClick={() => setFilters(NO_FILTERS)}>
              Clear all filters
            </button>
          </div>
        )}

        {tab === 'access' ? (
          <LogPanel title="Access log" state={access.state} onOlder={access.loadOlder} onRetry={access.reload}>
            {(items) => (
              <AccessTable
                items={items}
                onUser={(user) => update({ user })}
                onSubject={(subject) => update({ subject })}
              />
            )}
          </LogPanel>
        ) : (
          <LogPanel title="Change history" state={changes.state} onOlder={changes.loadOlder} onRetry={changes.reload}>
            {(items) => (
              <ChangeTable items={items} onUser={(user) => update({ user })} onRecord={(record) => update({ record })} />
            )}
          </LogPanel>
        )}
      </div>
    </div>
  )
}

function FilterChip({ text, onRemove }: { text: string; onRemove: () => void }) {
  return (
    <span className="audit-chip">
      {text}
      <button type="button" className="audit-chip__remove" onClick={onRemove} aria-label={`Remove filter: ${text}`}>
        <X size={14} aria-hidden="true" />
      </button>
    </span>
  )
}

type LogPanelProps<T> = {
  title: string
  state: AuditLogState<T>
  onOlder: () => void
  onRetry: () => void
  children: (items: T[]) => ReactNode
}

/** The table card with its loading, error, empty and "show older" states. */
function LogPanel<T>({ title, state, onOlder, onRetry, children }: LogPanelProps<T>) {
  if (state.kind === 'loading') {
    return (
      <p className="admin__state" role="status">
        <LoaderCircle size={18} className="spin" aria-hidden="true" />
        Loading the {title.toLowerCase()}…
      </p>
    )
  }
  if (state.kind === 'error') {
    return (
      <div className="admin__state admin__state--error" role="alert">
        <CircleAlert size={18} aria-hidden="true" />
        <span>The {title.toLowerCase()} could not be loaded. {state.message}</span>
        <button type="button" className="button button--small" onClick={onRetry}>
          Try again
        </button>
      </div>
    )
  }

  const count = `${state.items.length}${state.nextBefore !== null ? '+' : ''}`
  return (
    <Panel title={`${title} (${count} ${state.items.length === 1 ? 'entry' : 'entries'})`}>
      {state.items.length === 0 ? (
        <p className="audit__empty">No entries match these filters.</p>
      ) : (
        <div className="admin__table-wrap">{children(state.items)}</div>
      )}
      {state.moreError && (
        <p className="admin__message admin__message--error audit__more-error" role="alert">
          <CircleAlert size={16} aria-hidden="true" />
          Older entries could not be loaded. {state.moreError}
        </p>
      )}
      {state.nextBefore !== null && (
        <div className="audit__more">
          <button type="button" className="button" onClick={onOlder} disabled={state.more}>
            {state.more && <LoaderCircle size={14} className="spin" aria-hidden="true" />}
            {state.more ? 'Loading…' : 'Show older entries'}
          </button>
        </div>
      )}
    </Panel>
  )
}

function When({ at, traceId }: { at: string; traceId: string | null }) {
  return (
    <time dateTime={at} title={traceId ? `Trace id ${traceId}` : undefined}>
      {timestampFormat.format(new Date(at))}
    </time>
  )
}

/** The acting user as a link that filters on them; "System" when no user (API start, command line). */
function Who({ id, name, onPick }: { id: number | null; name: string | null; onPick: (user: Named) => void }) {
  if (id === null) {
    return <span className="audit__system">System</span>
  }
  const label = name ?? `User #${id}`
  return (
    <button type="button" className="audit__link" onClick={() => onPick({ id, name: label })} title={`Show only entries by ${label}`}>
      {label}
    </button>
  )
}

type AccessTableProps = {
  items: AccessEntry[]
  onUser: (user: Named) => void
  onSubject: (subject: Named & { type: string }) => void
}

function AccessTable({ items, onUser, onSubject }: AccessTableProps) {
  return (
    <table className="admin-table audit-table">
      <thead>
        <tr>
          <th scope="col">When</th>
          <th scope="col">Who</th>
          <th scope="col">What</th>
          <th scope="col">Details</th>
          <th scope="col">IP address</th>
        </tr>
      </thead>
      <tbody>
        {items.map((entry) => (
          <tr key={entry.id}>
            <td className="admin-table__date">
              <When at={entry.occurredAt} traceId={entry.traceId} />
            </td>
            <td>
              <Who id={entry.userId} name={entry.userName} onPick={onUser} />
            </td>
            <td>
              <span className={`audit-event audit-event--${entry.event.split('.')[0]}${entry.event.endsWith('.failed') || entry.event.endsWith('.refused') || entry.event === 'account.locked' ? ' audit-event--warning' : ''}`}>
                {eventLabel(entry.event)}
              </span>
            </td>
            <td className="audit-table__details">
              {entry.subjects.length > 0 && (
                <span className="audit-subjects">
                  <span className="audit-subjects__label">{entry.subjectType === 'CrewMember' ? 'Crew shown:' : 'Users shown:'}</span>
                  {entry.subjects.map((subject) => (
                    <button
                      key={subject.id}
                      type="button"
                      className="audit-subject"
                      onClick={() => onSubject({ ...subject, type: entry.subjectType ?? 'CrewMember' })}
                      title={`Who saw ${subject.name}`}
                    >
                      {subject.name}
                    </button>
                  ))}
                </span>
              )}
              {entry.detail && <span className="audit-table__detail">{entry.detail}</span>}
            </td>
            <td className="audit-table__ip">{entry.ipAddress ?? '—'}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

type ChangeTableProps = {
  items: ChangeEntry[]
  onUser: (user: Named) => void
  onRecord: (record: Named & { type: string }) => void
}

function ChangeTable({ items, onUser, onRecord }: ChangeTableProps) {
  return (
    <table className="admin-table audit-table">
      <thead>
        <tr>
          <th scope="col">When</th>
          <th scope="col">Who</th>
          <th scope="col">What</th>
          <th scope="col">Record</th>
          <th scope="col">Values</th>
        </tr>
      </thead>
      <tbody>
        {items.map((entry) => {
          const name = `#${entry.entityId}`
          return (
            <tr key={entry.id}>
              <td className="admin-table__date">
                <When at={entry.occurredAt} traceId={entry.traceId} />
              </td>
              <td>
                <Who id={entry.userId} name={entry.userName} onPick={onUser} />
              </td>
              <td>
                <span className={`audit-action audit-action--${entry.action.toLowerCase()}`}>{ACTION_LABELS[entry.action]}</span>
              </td>
              <td>
                <button
                  type="button"
                  className="audit__link"
                  onClick={() => onRecord({ id: entry.entityId, name, type: entry.entityType })}
                  title="Show only the history of this record"
                >
                  {recordLabel(entry.entityType)} {name}
                </button>
              </td>
              <td>
                <Changes action={entry.action} changes={entry.changes} />
              </td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}

/** Changed columns: "old → new" for a change, the value for an addition or removal. */
function Changes({ action, changes }: { action: ChangeEntry['action']; changes: Record<string, ColumnChange> }) {
  const columns = Object.entries(changes)
  if (columns.length === 0) {
    return <span className="admin-table__none">No values</span>
  }
  return (
    <dl className="audit-changes">
      {columns.map(([column, change]) => (
        <div key={column} className="audit-changes__row">
          <dt>{columnLabel(column)}</dt>
          <dd>
            {action === 'Update' ? (
              <>
                <span className="audit-changes__old">{formatValue(change.old)}</span>
                <span aria-label="changed to"> → </span>
                <span className="audit-changes__new">{formatValue(change.new)}</span>
              </>
            ) : (
              formatValue(action === 'Delete' ? change.old : change.new)
            )}
          </dd>
        </div>
      ))}
    </dl>
  )
}

const SEARCH_DELAY_MS = 300

type PersonSearchState =
  | { kind: 'idle' }
  | { kind: 'searching' }
  | { kind: 'done'; people: PersonMatch[] }
  | { kind: 'error'; message: string }

/** Finds a user or crew member by name, email or employee number; picking one sets a filter and clears the box. */
function PersonSearch({ label, hint, onPick }: { label: string; hint: string; onPick: (person: PersonMatch) => void }) {
  const [text, setText] = useState('')
  const [result, setResult] = useState<PersonSearchState>({ kind: 'idle' })
  const inputId = useId()
  const listId = useId()
  const search = text.trim()

  useEffect(() => {
    if (search.length < 2) {
      return
    }
    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      setResult({ kind: 'searching' })
      findPeople(search, controller.signal).then(
        (people) => setResult({ kind: 'done', people }),
        (error: unknown) => {
          if (!controller.signal.aborted) {
            setResult({ kind: 'error', message: describeApiError(error, AUDIT_TIMEOUT_MS) })
          }
        },
      )
    }, SEARCH_DELAY_MS)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [search])

  const pick = (person: PersonMatch) => {
    onPick(person)
    setText('')
    setResult({ kind: 'idle' })
  }

  const open = search.length >= 2 && result.kind !== 'idle'

  return (
    <div className="audit-field audit-person">
      <label className="audit-field__label" htmlFor={inputId}>
        {label}
      </label>
      <span className="audit-person__box">
        <Search size={15} className="audit-person__icon" aria-hidden="true" />
        <input
          id={inputId}
          type="search"
          value={text}
          placeholder="Name, email or employee no."
          autoComplete="off"
          aria-describedby={`${inputId}-hint`}
          aria-controls={open ? listId : undefined}
          aria-expanded={open}
          onChange={(e) => {
            setText(e.target.value)
            if (e.target.value.trim().length < 2) setResult({ kind: 'idle' })
          }}
          onKeyDown={(e) => {
            if (e.key === 'Escape') {
              setText('')
              setResult({ kind: 'idle' })
            }
          }}
        />
      </span>
      <span id={`${inputId}-hint`} className="audit-field__hint">
        {hint}
      </span>
      {open && (
        <div id={listId} className="audit-person__results" role="region" aria-label="Search results" aria-live="polite">
          {result.kind === 'searching' && <p className="audit-person__note">Searching…</p>}
          {result.kind === 'error' && <p className="audit-person__note audit-person__note--error">{result.message}</p>}
          {result.kind === 'done' && result.people.length === 0 && <p className="audit-person__note">No one found.</p>}
          {result.kind === 'done' && result.people.length > 0 && (
            <ul>
              {result.people.map((person) => (
                <li key={`${person.type}-${person.id}`}>
                  <button type="button" className="audit-person__option" onClick={() => pick(person)}>
                    <span className="audit-person__name">{person.name}</span>
                    <span className="audit-person__detail">
                      {person.type === 'User' ? 'User' : 'Crew member'} · {person.detail}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  )
}
