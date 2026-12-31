import type { ApiSchemas, Narrow } from '../../../../api/apiTypes.ts'

// The record update API (docs/architecture/crew-medical-records.md, sections 12 and 14).

export const UPDATE_TYPES = ['update', 'add', 'correct', 'end-use'] as const
export type UpdateType = (typeof UPDATE_TYPES)[number]
export type UpdateStatus = 'draft' | 'pending-approval' | 'applied' | 'rejected' | 'withdrawn'

export type RecordUpdate = Narrow<ApiSchemas['RecordChangeView'], { type: UpdateType; status: UpdateStatus }>
export type UpdateOptions = ApiSchemas['RecordChangeOptionsView']
export type ChangeableRecord = ApiSchemas['ChangeableRecordView']
export type UpdateField = ApiSchemas['RecordChangeFieldView']
export type UpdateDocument = ApiSchemas['RecordChangeDocumentView']
export type UpdateValues = ApiSchemas['RecordChangeValues']
export type UpdateStart = ApiSchemas['RecordChangeStartInput']
export type UpdateSubmitted = ApiSchemas['RecordChangeSubmittedView']
export type UpdateApprovals = ApiSchemas['RecordChangeApprovalsView']
export type UpdateApprovalItem = ApiSchemas['RecordChangeApprovalItem']
export type NextReview = ApiSchemas['NextReviewView']

/** The steps that save the draft. */
export type SavedUpdateStep = 'request' | 'information'
export const UPDATE_STEPS = ['request', 'information', 'documents', 'review', 'complete'] as const
export type UpdateStep = (typeof UPDATE_STEPS)[number]
