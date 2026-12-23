import { requestJson } from '../../../../services/http.ts'
import type { IntegrityView } from '../types.ts'

const AUDIT_BASE = '/api/audit'

/** A check takes longer than a read: it walks the client's whole chain. */
export const VERIFY_TIMEOUT_MS = 60_000

/** The problem code of a verify that found another check running (section 18.1). */
export const CHECK_RUNNING = 'check-running'

/**
 * The client's audit integrity (sections 18.1 and 18.5). `latest` needs ViewAuditTrail; `verify` needs
 * VerifyAuditIntegrity, runs a check now and answers with the stored result. Both answer 403 without their permission,
 * and `verify` answers 409 `check-running` while another check runs.
 */
export interface IntegrityService {
  latest(signal?: AbortSignal): Promise<IntegrityView>
  verify(signal?: AbortSignal): Promise<IntegrityView>
}

export const apiIntegrityService: IntegrityService = {
  latest: (signal) => requestJson<IntegrityView>('/integrity', { base: AUDIT_BASE, signal }),
  verify: (signal) =>
    requestJson<IntegrityView>('/integrity/verify', { base: AUDIT_BASE, method: 'POST', signal, timeoutMs: VERIFY_TIMEOUT_MS }),
}

// TODO(audit-schedule): a scheduled integrity check is out of scope (section 18.7); a check runs only when asked.
