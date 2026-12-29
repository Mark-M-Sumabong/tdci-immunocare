import { useEffect, useRef } from 'react'
import { loadRecordRenewal } from '../../crew-medical-records/services/recordRenewal.ts'
import { useKept } from '../tracking/hub/useKept.ts'
import { writeRenewalToUrl } from './renewalUrl.ts'
import { useMedicalRequestForm } from './wizard/MedicalRequestFormContext.ts'

/** Fills in the crew member and purpose once. The answer says how that went; `busy` is false without a renewal. */
export function useRenewalStart(crewId: number | null): { busy: boolean; error: string | null; retry: () => void } {
  const form = useMedicalRequestForm()
  const start = useKept(`renewal-${crewId}`, (signal) => (crewId === null ? Promise.resolve(null) : loadRecordRenewal(crewId, signal)))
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

  // In the address until the draft is saved, so a reload starts the renewal again.
  const waiting = crewId !== null && form.draft === null
  useEffect(() => {
    if (!waiting) return undefined
    writeRenewalToUrl(crewId)
    return () => writeRenewalToUrl(null)
  }, [crewId, waiting])

  return { busy: crewId !== null && start.busy, error: start.error, retry: start.retry }
}
