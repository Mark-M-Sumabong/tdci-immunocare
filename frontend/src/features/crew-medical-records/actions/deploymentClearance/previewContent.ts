import type { ClearanceForm } from './clearanceForm.ts'
import { clt } from './clearanceText.ts'
import type { Clearance, ClearanceReadiness } from './types.ts'

export type PreviewContent = {
  company: string | null
  crew: Clearance['crew']
  deploymentType: string
  vessel: string | null
  joinDate: string | null
  validFrom: string | null
  validUntil: string | null
  withRestrictions: boolean
  clearance: Clearance | null
}

/** The draft as it is on screen, saved or not. */
export const formPreview = (options: ClearanceReadiness, form: ClearanceForm, clearance: Clearance | null): PreviewContent => ({
  company: clearance?.companyName ?? null,
  crew: options.crew,
  deploymentType: form.deploymentType,
  vessel: form.vessel.trim() || null,
  joinDate: form.joinDate || null,
  validFrom: form.validFrom || null,
  validUntil: form.validUntil || null,
  withRestrictions: options.readiness.withRestrictions,
  clearance,
})

export const savedPreview = (clearance: Clearance): PreviewContent => ({ ...clearance, company: clearance.companyName, clearance })

/** What goes on a page that nobody may rely on; null for an issued clearance that holds. */
export function watermark(clearance: Clearance | null): string | null {
  if (!clearance || clearance.status === 'draft' || clearance.status === 'pending-approval') return clt('preview.draft')
  if (clearance.status === 'approved') return clt('preview.notIssued')
  return clearance.validity === 'valid' || clearance.validity === 'not-yet-valid' ? null : clt('preview.stopped')
}
