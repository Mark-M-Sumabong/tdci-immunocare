import { describeApiError } from '../../../api/apiError.ts'
import { apiFetch } from '../../../api/apiFetch.ts'
import type { ConflictCode, FieldErrors, ScheduleWarning } from '../types/medicalRequest.ts'

export const MEDICAL_REQUESTS_TIMEOUT_MS = 15_000
export const MEDICAL_REQUESTS_BASE = '/api/medical-requests'

/** What went wrong with a Create Medical Request call, so the screen can react to each case. */
export type ApiProblemKind =
  /** 400: `fieldErrors` holds messages by field key. */
  | 'validation'
  /** 403: the user's role doesn't allow this. */
  | 'forbidden'
  /** 404: not found, another client's record, or another user's draft. */
  | 'not-found'
  /** 409: `conflictCode` says which conflict. */
  | 'conflict'
  /** The API is down or answered with something unexpected. */
  | 'unavailable'

/** A failed API call, with the parts of the RFC 9457 problem details the screen needs. */
export class ApiProblem extends Error {
  readonly kind: ApiProblemKind
  readonly status: number
  readonly fieldErrors: FieldErrors
  readonly conflictCode: ConflictCode | null
  readonly traceId: string | null
  /** A Step 3 400 also carries the schedule's warnings (section 12.9); empty otherwise. */
  readonly warnings: ScheduleWarning[]

  constructor(
    kind: ApiProblemKind,
    status: number,
    message: string,
    options: {
      fieldErrors?: FieldErrors
      conflictCode?: ConflictCode | null
      traceId?: string | null
      warnings?: ScheduleWarning[]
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
}

async function readProblem(response: Response): Promise<ProblemBody> {
  try {
    return (await response.json()) as ProblemBody
  } catch {
    return {}
  }
}

/** Turns a non-2xx response into an ApiProblem. */
async function toProblem(response: Response): Promise<ApiProblem> {
  const body = await readProblem(response)
  const message = body.detail ?? body.title ?? `The API responded with HTTP ${response.status}.`
  const traceId = body.traceId ?? null
  switch (response.status) {
    case 400:
      return new ApiProblem('validation', 400, message, { fieldErrors: body.errors ?? {}, traceId, warnings: body.warnings ?? [] })
    case 403:
      return new ApiProblem('forbidden', 403, 'The API refused: your role does not allow creating medical requests.', { traceId })
    case 404:
      return new ApiProblem('not-found', 404, message, { traceId })
    case 409:
      return new ApiProblem('conflict', 409, message, {
        conflictCode: body.code === 'stale-version' || body.code === 'not-a-draft' ? body.code : null,
        traceId,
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

/** Sends a JSON request to the Create Medical Request API and returns the parsed body; throws ApiProblem otherwise. */
export async function requestJson<T>(
  path: string,
  options: { method?: 'GET' | 'POST' | 'PUT'; query?: Record<string, string | number | null | undefined>; body?: unknown; signal?: AbortSignal } = {},
): Promise<T> {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(options.query ?? {})) {
    if (value !== undefined && value !== null && value !== '') {
      params.set(key, String(value))
    }
  }
  const url = `${MEDICAL_REQUESTS_BASE}${path}${params.size > 0 ? `?${params.toString()}` : ''}`
  const timeout = AbortSignal.timeout(MEDICAL_REQUESTS_TIMEOUT_MS)
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
  }

  const response = await apiFetch(url, {
    method: options.method ?? 'GET',
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
    signal: options.signal ? AbortSignal.any([options.signal, timeout]) : timeout,
  })
  if (!response.ok) {
    throw await toProblem(response)
  }
  return (await response.json()) as T
}
