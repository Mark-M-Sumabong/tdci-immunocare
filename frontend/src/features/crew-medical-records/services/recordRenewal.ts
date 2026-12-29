import type { ApiSchemas } from '../../../api/apiTypes.ts'
import { recordsJson } from './recordsHttp.ts'

/** What Request Renewal fills in on a new medical request (decision 11). No clinical detail. */
export type RecordRenewal = ApiSchemas['RecordRenewalView']

export const loadRecordRenewal = (crewId: number, signal?: AbortSignal) => recordsJson<RecordRenewal>(`/${crewId}/renewal`, { signal })
