import type { AtRiskList, ComplianceFilterOptions, ComplianceReport, ComplianceScope, CrewCompliance, Person } from '../compliance/types.ts'
import { recordsJson } from './recordsHttp.ts'

/** The Compliance Report's figures (H1). The server keeps them for a minute. */
export interface ComplianceService {
  report(scope: ComplianceScope, signal?: AbortSignal): Promise<ComplianceReport>
  filterOptions(signal?: AbortSignal): Promise<ComplianceFilterOptions>
  /** Logged: it names crew. */
  atRisk(scope: ComplianceScope, page: number, pageSize: number, signal?: AbortSignal): Promise<AtRiskList>
  /** Logged: it names a crew member. */
  crew(crewId: number, signal?: AbortSignal): Promise<CrewCompliance>
  /** The other users who can open the report. */
  recipients(signal?: AbortSignal): Promise<Person[]>
  /** Sends them a notice. It gives no access. */
  share(userIds: readonly number[], scope: ComplianceScope): Promise<void>
  /** A shared report's filters; 404 unless it was shared with the user, or by them. */
  shared(id: number, signal?: AbortSignal): Promise<ComplianceScope>
}

export const apiComplianceService: ComplianceService = {
  report: (scope, signal) => recordsJson<ComplianceReport>('/compliance', { query: { ...scope }, signal }),
  filterOptions: (signal) => recordsJson<ComplianceFilterOptions>('/compliance/filters', { signal }),
  atRisk: (scope, page, pageSize, signal) => recordsJson<AtRiskList>('/compliance/at-risk', { query: { ...scope, page, pageSize }, signal }),
  crew: (crewId, signal) => recordsJson<CrewCompliance>(`/compliance/crew/${crewId}`, { signal }),
  recipients: async (signal) => (await recordsJson<{ users: Person[] }>('/compliance/share-options', { signal })).users,
  share: async (userIds, scope) => {
    await recordsJson('/compliance/share', { method: 'POST', body: { userIds, scope } })
  },
  shared: async (id, signal) => (await recordsJson<{ scope: ComplianceScope }>(`/compliance/shares/${id}`, { signal })).scope,
}
