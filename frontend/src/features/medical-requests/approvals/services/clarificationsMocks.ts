import { ApiProblem } from '../../services/http.ts'
import type { Message } from '../../detail/tabs/communication/types.ts'
import type { ApprovalItem, ClarificationInput, ClarificationItem, ClarificationOptions, ClarificationRound, ClarificationSaved, ClarificationTab } from '../types.ts'
import { sampleApprovals } from './approvalsMocks.ts'
import type { ClarificationServices } from './index.ts'

// Made-up clarifications for tests and demos; names are invented. The mocks keep the API's rules the screens rely on:
// one open question per request, three rounds, one draft per user, the first answer winning, and the same key never
// asking or answering twice. Scopes aren't imitated.

const ME = 'Mara Santos'
const TIME = { dueAt: '2026-12-29T02:00:00Z', minutes: 240, targetMinutes: 480, minutesPerDay: 480, overdue: false, paused: false, percent: 50 }
const MAX_ROUNDS = 3

type Stored = ClarificationRound & { request: ApprovalItem; draft: ClarificationInput | null }

const base = (id: number, more: Partial<ApprovalItem>): ApprovalItem => ({
  ...sampleApprovals[0],
  itemKey: `request-${id}`,
  requestId: id,
  requestNumber: `IMC-REQ-2026-${String(id).padStart(6, '0')}`,
  priority: 'Standard',
  ...more,
})

function stored(id: number, request: ApprovalItem, more: Partial<Stored> = {}): Stored {
  return {
    id,
    version: 1,
    status: 'Open',
    round: 1,
    reasonCode: 'missing-info',
    reasonName: 'Missing information',
    requestedByName: ME,
    recipientNames: ['Rosa Lim'],
    threadId: 900 + id,
    sentAt: '2026-12-28T02:00:00Z',
    dueAt: TIME.dueAt,
    time: TIME,
    answeredAt: null,
    answeredByName: null,
    endedAt: null,
    changes: null,
    allowedActions: ['withdraw'],
    request,
    draft: null,
    ...more,
  }
}

const asked: Pick<ApprovalItem, 'status' | 'allowedActions'> = { status: 'ClarificationRequested', allowedActions: [] }

export function sampleClarifications(): Stored[] {
  return [
    // Asked of the user, and late.
    stored(1, base(21, { ...asked, crew: { id: 121, name: 'Garcia, Gil', code: 'CRW-0121' } }), {
      requestedByName: 'Dana Cruz',
      recipientNames: [ME, 'Rosa Lim'],
      reasonName: 'Deployment details',
      time: { ...TIME, minutes: 120, overdue: true, percent: 100 },
      allowedActions: ['respond'],
    }),
    // Asked by the user.
    stored(2, base(22, { ...asked, crew: { id: 122, name: 'Hizon, Hana', code: 'CRW-0122' } })),
    // Answered with a revision.
    stored(3, base(23, { status: 'Revised', version: 4, crew: { id: 123, name: 'Ignacio, Ivy', code: 'CRW-0123' } }), {
      status: 'Answered',
      time: null,
      answeredAt: '2026-12-28T04:00:00Z',
      answeredByName: 'Rosa Lim',
      changes: {
        fields: [{ field: 'targetCompletionDate', before: '2027-01-08', after: '2027-01-12' }],
        documents: [{ documentType: 'Passport', replaces: true }],
      },
      allowedActions: [],
    }),
  ]
}

const problem = (kind: 'conflict' | 'not-found', code: string | null = null) => new ApiProblem(kind, kind === 'conflict' ? 409 : 404, 'Refused.', { code })

const IN_TAB: Record<ClarificationTab, (row: Stored) => boolean> = {
  clarification: (row) => row.status === 'Draft' || row.allowedActions.length > 0,
  'pending-response': (row) => row.status === 'Open',
  revised: (row) => row.status === 'Answered',
}

const toItem = (row: Stored): ClarificationItem => ({
  clarificationId: row.id,
  version: row.version,
  status: row.status,
  round: row.round,
  reasonCode: row.reasonCode,
  reasonName: row.reasonName,
  requestedByName: row.requestedByName,
  time: row.time,
  answeredAt: row.answeredAt,
  answeredByName: row.answeredByName,
  allowedActions: row.allowedActions,
  request: row.request,
  sentAt: row.status === 'Draft' ? null : row.sentAt,
  dueAt: row.status === 'Draft' ? null : row.dueAt,
})

function message(id: number, name: string, text: string, more: Partial<Message> = {}): Message {
  return {
    id,
    author: { kind: 'User', name, detail: null },
    recordedBy: null,
    source: 'Portal',
    receivedAt: null,
    postedAt: '2026-12-28T02:00:00Z',
    editedAt: null,
    retracted: false,
    body: { blocks: [{ type: 'paragraph', spans: [{ type: 'text', text }] }] },
    attachments: [],
    looksClinical: false,
    delivery: null,
    mine: name === ME,
    editable: false,
    retractable: name === ME,
    version: 1,
    ...more,
  }
}

export function mockClarificationServices(rows: Stored[] = sampleClarifications()): ClarificationServices {
  const messages = new Map<number, Message[]>(
    rows.map((row) => [
      row.threadId,
      [
        message(row.id * 10, row.requestedByName ?? '', 'Please confirm the deployment date.', {
          attachments: [{ id: 70 + row.id, fileName: 'checklist.pdf', contentType: 'application/pdf', sizeBytes: 20_480, documentType: 'Other' }],
        }),
        ...(row.status === 'Answered' ? [message(row.id * 10 + 1, 'Rosa Lim', 'I moved the target date and replaced the passport.')] : []),
      ],
    ]),
  )
  const answers = new Map<string, ClarificationSaved>()
  const once = (key: string, act: () => ClarificationSaved): Promise<ClarificationSaved> => {
    const saved = answers.get(key) ?? act()
    answers.set(key, saved)
    return Promise.resolve(saved)
  }
  const requestOf = (id: number) => rows.find((row) => row.request.requestId === id)?.request ?? sampleApprovals.find((row) => row.requestId === id)
  const sent = (id: number) => rows.filter((row) => row.request.requestId === id && row.status !== 'Draft' && row.status !== 'Withdrawn')
  const openOf = (id: number) => rows.find((row) => row.request.requestId === id && row.status === 'Open')
  const cannot = (id: number) => (openOf(id) ? 'clarification-open' : sent(id).length >= MAX_ROUNDS ? 'clarification-limit' : null)
  const put = (row: Stored) => {
    rows = [...rows.filter((other) => other.id !== row.id), row]
    return { id: row.id, looksClinical: false }
  }
  const nextId = () => Math.max(0, ...rows.map((row) => row.id)) + 1
  const find = (requestId: number, id: number, version: number) => {
    const row = rows.find((candidate) => candidate.id === id && candidate.request.requestId === requestId)
    if (!row) throw problem('not-found')
    if (row.status !== 'Open') throw problem('conflict', 'clarification-not-open')
    if (row.version !== version) throw problem('conflict', 'stale-version')
    return row
  }
  const attempt = <T,>(act: () => T | Promise<T>): Promise<T> => new Promise((resolve) => resolve(act()))

  return {
    clarifications: {
      list: ({ tab, q, page = 1, pageSize = 10 }) => {
        const text = q?.toLowerCase()
        const found = rows.filter((row) => !text || `${row.request.requestNumber} ${row.request.crew.name}`.toLowerCase().includes(text))
        const inTab = (id: ClarificationTab) => found.filter(IN_TAB[id])
        const shown = inTab(tab)
        return Promise.resolve({
          items: shown.slice((page - 1) * pageSize, page * pageSize).map(toItem),
          counts: { clarification: inTab('clarification').length, pendingResponse: inTab('pending-response').length, revised: inTab('revised').length },
          total: shown.length,
          page,
          pageSize,
        })
      },
      dashboard: () =>
        Promise.resolve({
          open: rows.filter(IN_TAB['pending-response']).length,
          averageMinutes: 210,
          answered: 8,
          minutesPerDay: 480,
          compliancePercent: 88,
          counted: 8,
          calculatedAt: '2026-12-28T05:00:00Z',
        }),
      ofRequest: (requestId) => {
        const code = cannot(requestId)
        const roundsLeft = MAX_ROUNDS - sent(requestId).length
        return Promise.resolve({
          requestId,
          rounds: rows.filter((row) => row.request.requestId === requestId && row.status !== 'Draft').sort((a, b) => b.id - a.id),
          roundsLeft,
          canAsk: code === null,
          cannotAskCode: code,
          suggestEscalation: roundsLeft === 0,
        })
      },
      options: (requestId) => {
        const draft = rows.find((row) => row.request.requestId === requestId && row.status === 'Draft')?.draft
        return Promise.resolve(sampleOptions(requestId, {
          requestVersion: requestOf(requestId)?.version ?? 1,
          round: sent(requestId).length + 1,
          roundsLeft: MAX_ROUNDS - sent(requestId).length,
          cannotAskCode: cannot(requestId),
          draft: draft
            ? { reasonCode: draft.reasonCode, message: draft.message, recipientUserIds: draft.recipientUserIds, crewUpdate: draft.crewUpdate, files: draft.attachmentIds.map((id) => ({ id, fileName: `file-${id}.pdf`, documentType: 'Other', sizeBytes: 1024 })) }
            : null,
        }))
      },
      saveDraft: (requestId, input) =>
        attempt(() => {
          const request = requestOf(requestId)
          if (!request) throw problem('not-found')
          const old = rows.find((row) => row.request.requestId === requestId && row.status === 'Draft')
          const reasonName = sampleOptions(requestId).reasons.find((reason) => reason.code === input.reasonCode)?.name ?? null
          return put(stored(old?.id ?? nextId(), request, { status: 'Draft', round: sent(requestId).length + 1, reasonCode: input.reasonCode, reasonName, time: null, draft: input, allowedActions: ['edit-draft'] }))
        }),
      discardDraft: (requestId) => {
        rows = rows.filter((row) => row.request.requestId !== requestId || row.status !== 'Draft')
        return Promise.resolve()
      },
      send: (requestId, input, key) =>
        attempt(() =>
          once(key, () => {
            const request = requestOf(requestId)
            const code = cannot(requestId)
            if (!request) throw problem('not-found')
            if (code) throw problem('conflict', code)
            if (request.version !== input.version) throw problem('conflict', 'stale-version')
            const round = sent(requestId).length + 1
            const id = nextId()
            rows = rows.filter((row) => row.request.requestId !== requestId || row.status !== 'Draft')
            const options = sampleOptions(requestId)
            const row = stored(id, { ...request, ...asked, allowedActions: [], version: request.version + 1 }, {
              round,
              reasonCode: input.reasonCode,
              reasonName: options.reasons.find((reason) => reason.code === input.reasonCode)?.name ?? null,
              recipientNames: options.recipients.filter((person) => input.recipientUserIds.includes(person.userId)).map((person) => person.name),
            })
            messages.set(row.threadId, [message(id * 10, ME, input.message ?? '')])
            return put(row)
          }),
        ),
      respond: (requestId, id, input, key) =>
        attempt(() =>
          once(key, () => {
            const row = find(requestId, id, input.version)
            if (input.message) {
              messages.get(row.threadId)?.push(message(id * 10 + 1, ME, input.message))
            }
            return put({
              ...row,
              version: row.version + 1,
              status: 'Answered',
              time: null,
              answeredAt: '2026-12-28T05:00:00Z',
              answeredByName: ME,
              allowedActions: [],
              request: { ...row.request, status: 'Revised', version: row.request.version + 1, allowedActions: ['approve', 'reject', 'escalate'] },
            })
          }),
        ),
      withdraw: (requestId, id, version, key) =>
        attempt(() =>
          once(key, () => {
            const row = find(requestId, id, version)
            return put({ ...row, version: version + 1, status: 'Withdrawn', time: null, allowedActions: [], endedAt: '2026-12-28T05:00:00Z' })
          }),
        ),
    },
    templates: { get: (_id, reason) => Promise.resolve(`Please check the details about “${reason}” and update the request.`) },
    messages: {
      list: (threadId) => Promise.resolve({ items: [...(messages.get(threadId) ?? [])], hasOlder: false }),
      post: () => Promise.reject(problem('not-found')),
      edit: () => Promise.reject(problem('not-found')),
      retract: () => Promise.reject(problem('not-found')),
      markRead: () => Promise.resolve(),
    },
    files: {
      documentTypes: () => Promise.resolve([]),
      upload: () => Promise.reject(problem('not-found')),
      content: () => Promise.reject(problem('not-found')),
    },
  }
}

export function sampleOptions(requestId: number, more: Partial<ClarificationOptions> = {}): ClarificationOptions {
  return {
    requestId,
    requestVersion: 1,
    reasons: [
      { code: 'missing-info', name: 'Missing information' },
      { code: 'deployment', name: 'Deployment details' },
    ],
    recipients: [
      { userId: 1, name: 'Rosa Lim', group: 'Requester', preselected: true, canRespond: true },
      { userId: 2, name: 'Omar Reyes', group: 'DeploymentOfficer', preselected: false, canRespond: true },
      { userId: 3, name: 'Tess Uy', group: 'ClinicCoordinator', preselected: false, canRespond: true },
      { userId: 4, name: 'Vic Yap', group: 'Other', preselected: false, canRespond: false },
    ],
    messageMaxLength: 500,
    maxAttachments: 5,
    responseWorkingHours: 8,
    hoursPerWorkingDay: 8,
    dueAt: TIME.dueAt,
    targetCompletion: '2027-01-08',
    targetWorkingDays: 7,
    round: 1,
    roundsLeft: 3,
    cannotAskCode: null,
    crewUpdateAllowed: true,
    draft: null,
    ...more,
  }
}
