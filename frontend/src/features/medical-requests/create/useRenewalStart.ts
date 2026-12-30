import { useEffect, useRef } from 'react'
import { loadRecordRenewal } from '../../crew-medical-records/services/recordRenewal.ts'
import { loadCertificateRequestStart } from '../../peme-certificates/services/index.ts'
import { loadRequestStart } from '../../workforce-readiness/services/index.ts'
import { useKept } from '../tracking/hub/useKept.ts'
import { writeWizardStart, type WizardStart } from './renewalUrl.ts'
import { useMedicalRequestForm } from './wizard/MedicalRequestFormContext.ts'

/** Only a renewal knows the record; a start from Workforce Readiness or a certificate has none to link. */
async function load({ kind, crewId, certificate }: WizardStart, signal: AbortSignal) {
  if (kind === 'renew') return loadRecordRenewal(crewId, signal)
  return { ...(await (certificate ? loadCertificateRequestStart(crewId, certificate, signal) : loadRequestStart(crewId, signal))), recordId: null }
}

/** Fills in the crew member and purpose once. The answer says how that went. */
export function useRenewalStart({ kind, crewId, certificate }: WizardStart): { busy: boolean; error: string | null; retry: () => void } {
  const form = useMedicalRequestForm()
  const start = useKept(`${kind}-${crewId}-${certificate ?? ''}`, (signal) => load({ kind, crewId, certificate }, signal))
  const latest = useRef(form)
  useEffect(() => {
    latest.current = form
  })

  const filled = useRef(false)
  useEffect(() => {
    if (!start.value || filled.current) return
    filled.current = true
    const { crew, purposeId, recordId } = start.value
    latest.current.setValue('crewMember', crew)
    if (purposeId !== null) latest.current.setValue('purposeId', purposeId)
    latest.current.setRenewal(recordId === null ? null : { crewId: crew.id, recordId })
  }, [start.value])

  // In the address until the draft is saved, so a reload starts it again.
  const waiting = form.draft === null
  useEffect(() => {
    if (!waiting) return undefined
    writeWizardStart({ kind, crewId, certificate })
    return () => writeWizardStart(null)
  }, [kind, crewId, certificate, waiting])

  return { busy: start.busy, error: start.error, retry: start.retry }
}
