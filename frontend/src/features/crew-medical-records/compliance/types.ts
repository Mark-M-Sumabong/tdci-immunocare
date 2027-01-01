import type { ApiSchemas } from '../../../api/apiTypes.ts'

// The Compliance Report's API (docs/architecture/crew-medical-records.md, section 19, part A). Status level only.

/** Exclusive: together they are everyone shown. In the order they are drawn. */
export const COMPLIANCE_CATEGORIES = ['compliant', 'expiring-soon', 'action-required', 'non-compliant'] as const
export type ComplianceCategory = (typeof COMPLIANCE_CATEGORIES)[number]

/** The filters as the API takes them and as a review or a share keeps them. */
export type ComplianceScope = ApiSchemas['ComplianceScope']
export type ComplianceReport = ApiSchemas['ComplianceReportView']
export type ComplianceInsight = ApiSchemas['ComplianceInsightView']
export type VesselCompliance = ApiSchemas['ComplianceVesselView']
export type ComplianceFilterOptions = ApiSchemas['ComplianceFilterOptionsView']
export type AtRiskList = ApiSchemas['AtRiskListView']
export type AtRiskRow = ApiSchemas['AtRiskRowView']
export type CrewCompliance = ApiSchemas['CrewComplianceView']
export type ReviewTask = ApiSchemas['ReviewTaskView']
export type ReviewTaskList = ApiSchemas['ReviewTaskListView']
export type Person = ApiSchemas['NamedReference']

export const MAX_REVIEWERS = 10
export const MAX_RECIPIENTS = 20
export const MAX_NOTES = 500
export const AT_RISK_PAGE_SIZE = 10
