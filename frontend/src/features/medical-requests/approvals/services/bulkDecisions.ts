import { requestJson } from '../../services/http.ts'
import type { BulkAction, BulkDecisionResult } from '../types.ts'
import { APPROVALS_BASE } from './approvalsQueue.ts'

/** 25 decisions, one after another, take longer than one call usually may. */
const BULK_TIMEOUT_MS = 90_000

export type BulkDecisionInput = { action: BulkAction; items: { requestId: number; version: number }[]; reason: string | null }

/** Decides up to 25 new requests, each on its own (decision 4). The same key never decides one twice. */
export interface BulkDecisionService {
  decide(input: BulkDecisionInput, idempotencyKey: string): Promise<BulkDecisionResult>
}

export const apiBulkDecisionService: BulkDecisionService = {
  decide: (input, key) =>
    requestJson<BulkDecisionResult>('/bulk', {
      base: APPROVALS_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': key },
      timeoutMs: BULK_TIMEOUT_MS,
    }),
}
