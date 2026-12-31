import type { ApiSchemas, Narrow } from '../../../../api/apiTypes.ts'

// The deployment clearance API (docs/architecture/crew-medical-records.md, sections 12 and 15).

export const CLEARANCE_STEPS = ['readiness', 'details', 'approve', 'document', 'complete'] as const
export type ClearanceStep = (typeof CLEARANCE_STEPS)[number]

export type ClearanceStatus = 'draft' | 'pending-approval' | 'approved' | 'issued' | 'rejected' | 'withdrawn' | 'revoked'

export type Clearance = Narrow<ApiSchemas['DeploymentClearanceView'], { status: ClearanceStatus }>
export type ClearanceReadiness = ApiSchemas['ClearanceReadinessView']
export type ClearanceChecks = ApiSchemas['ClearanceChecksView']
export type ClearanceValues = ApiSchemas['ClearanceInput']
export type ClearanceApprovals = ApiSchemas['ClearanceApprovalsView']
export type ClearanceApprovalItem = ApiSchemas['ClearanceApprovalItem']
export type ClearanceReasons = ApiSchemas['ClearanceReasonsView']
export type Verification = ApiSchemas['VerificationView']
