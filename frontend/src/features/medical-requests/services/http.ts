import { describeApiError } from '../../../api/apiError.ts'
import { apiFetch } from '../../../api/apiFetch.ts'
import type { ConflictCode, FieldErrors, OpenRequests, Readiness, ScheduleWarning, SubmittedRequestRef } from '../types/medicalRequest.ts'

export const MEDICAL_REQUESTS_TIMEOUT_MS = 15_000
/** An upload may carry 10 MB, so it gets longer than the other calls. */
export const UPLOAD_TIMEOUT_MS = 120_000
export const MEDICAL_REQUESTS_BASE = '/api/medical-requests'

/** What went wrong with a Create Medical Request call, so the screen can react to each case. */
export type ApiProblemKind =
  /** 400 (and 413 for an upload over the limit): `fieldErrors` holds messages by field key. */
  | 'validation'
  /** 403: the user's role doesn't allow this. */
  | 'forbidden'
  /** 404: not found, another client's record, or another user's draft. */
  | 'not-found'
  /** 409: `conflictCode` says which conflict. */
  | 'conflict'
  /** The API is down or answered with something unexpected. */
  | 'unavailable'

/** A requirement the approval found without a verified document (section 14.5). */
export type UnverifiedDocument = { documentType: string; state: 'missing' | 'pending-review' | 'rejected' }

/** A failed API call, with the parts of the RFC 9457 problem details the screen needs. */
export class ApiProblem extends Error {
  readonly kind: ApiProblemKind
  readonly status: number
  readonly fieldErrors: FieldErrors
  readonly conflictCode: ConflictCode | null
  readonly traceId: string | null
  /** A Step 3 400 also carries the schedule's warnings (section 12.9); empty otherwise. */
  readonly warnings: ScheduleWarning[]
  /** The problem's `code`, e.g. an upload's 'file-duplicate' (section 13.10) or a 409's; null without one. */
  readonly code: string | null
  /**
   * The readiness that failed: an advance-mode 400 of PUT .../review (section 13.10), or a submission's 400 not-ready
   * or 409 slot-taken (section 14.12); null otherwise.
   */
  readonly readiness: Readiness | null
  /** A 409 not-a-draft for the caller's own submitted request: which request, so the wizard can open its page. */
  readonly submitted: SubmittedRequestRef | null
  /** A 409 documents-not-verified of the approval (section 14.5): each requirement still unverified; empty otherwise. */
  readonly missing: UnverifiedDocument[]
  /** A 409 for a request already decided (X-17): whose decision came first. `by` is null when that account no longer exists. */
  readonly decided: { by: string | null; at: string } | null
  /** A submission's 409 duplicate-request (section 14.24): what is open already. */
  readonly duplicates: OpenRequests | null
  /** A 409 record-exists of the crew medical records: the record there is already. */
  readonly existingRecord: { entryId: number; recordNumber: string } | null

  constructor(
    kind: ApiProblemKind,
    status: number,
    message: string,
    options: {
      fieldErrors?: FieldErrors
      conflictCode?: ConflictCode | null
      traceId?: string | null
      warnings?: ScheduleWarning[]
      code?: string | null
      readiness?: Readiness | null
      submitted?: SubmittedRequestRef | null
      missing?: UnverifiedDocument[]
      decided?: { by: string | null; at: string } | null
      duplicates?: OpenRequests | null
      existingRecord?: { entryId: number; recordNumber: string } | null
    } = {},
  ) {
    super(message)
    this.name = 'ApiProblem'
    this.kind = kind
    this.status = status
    this.fieldErrors = options.fieldErrors ?? {}
    this.conflictCode = options.conflictCode ?? null
    this.traceId = options.traceId ?? null
    this.warnings = options.warnings ?? []
    this.code = options.code ?? null
    this.readiness = options.readiness ?? null
    this.submitted = options.submitted ?? null
    this.missing = options.missing ?? []
    this.decided = options.decided ?? null
    this.duplicates = options.duplicates ?? null
    this.existingRecord = options.existingRecord ?? null
  }
}

/** A sentence for the screen about any failed call: the API's own message for an ApiProblem, else a generic one. */
export function describeProblem(error: unknown): string {
  return error instanceof ApiProblem ? error.message : describeApiError(error, MEDICAL_REQUESTS_TIMEOUT_MS)
}

type ProblemBody = {
  title?: string
  detail?: string
  code?: string
  traceId?: string
  errors?: Record<string, string[]>
  warnings?: ScheduleWarning[]
  readiness?: Readiness
  /** 409 not-a-draft: the caller's own submitted request (section 14.12). */
  request?: SubmittedRequestRef
  /** 409 documents-not-verified (section 14.5). */
  missing?: UnverifiedDocument[]
  /** 409 for a request already decided (X-17). */
  decidedBy?: string | null
  decidedAt?: string
  /** 409 duplicate-request (section 14.24). */
  duplicates?: OpenRequests
  /** 409 record-exists (crew-medical-records.md, section 4). */
  entryId?: number
  recordNumber?: string
}

async function readProblem(response: Response): Promise<ProblemBody> {
  try {
    return (await response.json()) as ProblemBody
  } catch {
    return {}
  }
}

const CONFLICT_CODES: readonly ConflictCode[] = ['stale-version', 'not-a-draft', 'slot-taken', 'duplicate-request']

/** Turns a non-2xx response into an ApiProblem. */
async function toProblem(response: Response): Promise<ApiProblem> {
  const body = await readProblem(response)
  const message = body.detail ?? body.title ?? `The API responded with HTTP ${response.status}.`
  const traceId = body.traceId ?? null
  const code = body.code ?? null
  switch (response.status) {
    // 413: an upload body over the limit, answered with the same problem as a file over 10 MB.
    case 400:
    case 413:
      return new ApiProblem('validation', response.status, message, {
        fieldErrors: body.errors ?? {},
        traceId,
        warnings: body.warnings ?? [],
        code,
        readiness: body.readiness ?? null,
      })
    case 403:
      // A refusal with a code (e.g. an approval's 'own-request', section 9.3) keeps it, so the screen can explain it.
      return new ApiProblem('forbidden', 403, 'The API refused: your role does not allow creating medical requests.', { traceId, code })
    case 404:
      return new ApiProblem('not-found', 404, message, { traceId })
    case 409:
      return new ApiProblem('conflict', 409, message, {
        conflictCode: CONFLICT_CODES.find((known) => known === body.code) ?? null,
        traceId,
        code,
        // A submission's slot-taken is a validation problem too (section 14.12).
        fieldErrors: body.errors ?? {},
        readiness: body.readiness ?? null,
        submitted: body.request ?? null,
        missing: body.missing ?? [],
        decided: body.decidedAt ? { by: body.decidedBy ?? null, at: body.decidedAt } : null,
        duplicates: body.duplicates ?? null,
        existingRecord: body.entryId && body.recordNumber ? { entryId: body.entryId, recordNumber: body.recordNumber } : null,
      })
    default:
      return new ApiProblem(
        'unavailable',
        response.status,
        [502, 503, 504].includes(response.status) ? 'The API is unavailable. Make sure it is running.' : message,
        { traceId },
      )
  }
}

type RequestOptions = {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  query?: Record<string, string | number | null | undefined>
  /** Sent as JSON, or as it is for FormData (the browser sets the multipart boundary). */
  body?: unknown
  signal?: AbortSignal
  timeoutMs?: number
  /** Extra request headers, e.g. a submission's Idempotency-Key. */
  headers?: Record<string, string>
  /** The API path `path` is under; `/api/medical-requests` unless given (e.g. `/api/audit` for the integrity check). */
  base?: string
}

/** Sends a request to the Create Medical Request API; throws ApiProblem for any answer that isn't 2xx. */
async function send(path: string, accept: string, options: RequestOptions): Promise<Response> {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(options.query ?? {})) {
    if (value !== undefined && value !== null && value !== '') {
      params.set(key, String(value))
    }
  }
  const url = `${options.base ?? MEDICAL_REQUESTS_BASE}${path}${params.size > 0 ? `?${params.toString()}` : ''}`
  const timeout = AbortSignal.timeout(options.timeoutMs ?? MEDICAL_REQUESTS_TIMEOUT_MS)
  const headers: Record<string, string> = { ...options.headers, Accept: accept }
  const isForm = options.body instanceof FormData
  if (options.body !== undefined && !isForm) {
    headers['Content-Type'] = 'application/json'
  }

  const response = await apiFetch(url, {
    method: options.method ?? 'GET',
    headers,
    body: options.body === undefined ? undefined : isForm ? (options.body as FormData) : JSON.stringify(options.body),
    signal: options.signal ? AbortSignal.any([options.signal, timeout]) : timeout,
  })
  if (!response.ok) {
    throw await toProblem(response)
  }
  return response
}

/** Sends a request and returns the parsed JSON body; throws ApiProblem otherwise. */
export async function requestJson<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const response = await send(path, 'application/json', options)
  return (await response.json()) as T
}

/** Sends a request whose success has no body (204); throws ApiProblem otherwise. */
export async function requestNoContent(path: string, options: RequestOptions = {}): Promise<void> {
  await send(path, 'application/json', options)
}

/** Fetches a file as a Blob, typed as the API served it; throws ApiProblem otherwise. */
export async function requestBlob(path: string, options: RequestOptions = {}): Promise<Blob> {
  const response = await send(path, '*/*', options)
  return response.blob()
}

/** A file the API names itself, e.g. an export; `fileName` is null when the answer has none. */
export async function requestFile(path: string, options: RequestOptions = {}): Promise<{ blob: Blob; fileName: string | null }> {
  const response = await send(path, '*/*', options)
  const name = /filename="?([^";]+)"?/i.exec(response.headers.get('Content-Disposition') ?? '')
  return { blob: await response.blob(), fileName: name ? name[1] : null }
}
