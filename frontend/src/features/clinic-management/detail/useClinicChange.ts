import { useRef, useState } from 'react'
import { changeProblem } from '../changeProblem.ts'
import { ct } from '../clinicText.ts'
import type { ClinicChange, ClinicImpact } from '../types.ts'

export type ChangeFields = Partial<Record<string, string>>

export type Attempt = {
  /** What is missing; nothing is sent while there is any. */
  missing?: ChangeFields
  /** For a change that can affect appointments: what it would do. Asked before it is saved. */
  look?: () => Promise<ClinicImpact>
  /** `agreed` is how many affected appointments the user accepted. */
  send: (sent: { version: number; key: string; agreed: number | undefined }) => Promise<ClinicChange>
}

type Options = {
  /** The version the form was filled from. Only the one at opening counts: a newer clinic behind the dialog isn't what the user saw. */
  version: number
  /** The fields the form can show an error at. */
  fields: readonly string[]
  onSaved: () => void
  /** The clinic may be another one now, so the page should load it again. */
  onOutdated: () => void
}

export type ClinicChangeState = {
  busy: boolean
  fields: ChangeFields
  text: string | null
  /** Made on an older clinic: it can't be saved any more. */
  outdated: boolean
  /** What the change would do, once there is something to look at. */
  impact: ClinicImpact | null
  agreed: boolean
  setAgreed: (agreed: boolean) => void
  /** The form was edited, so what was looked at no longer counts. */
  edited: () => void
  submit: (attempt: Attempt) => Promise<void>
}

/** Whether saving needs another look first: somebody is affected, or a slot would hold too many. */
export const needsALook = (impact: ClinicImpact) => impact.affected > 0 || impact.overbookedSlots > 0

/**
 * One change of a clinic, from a dialog: what is missing, then what it affects, then saving (section 3.3). The server counts
 * again when saving; with another number than the user agreed to, they look again.
 */
export function useClinicChange({ version, fields, onSaved, onOutdated }: Options): ClinicChangeState {
  const [opened] = useState(version)
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState<{ fields: ChangeFields; text: string | null }>({ fields: {}, text: null })
  const [outdated, setOutdated] = useState(false)
  const [impact, setImpact] = useState<ClinicImpact | null>(null)
  const [agreed, setAgreed] = useState(false)
  // Kept only while the last attempt got no answer, so trying again never adds anything twice.
  const key = useRef<string | null>(null)

  const failed = (error: unknown) => {
    const shown = changeProblem(error, fields)
    if (!shown.keepKey) key.current = null
    if (shown.code === 'stale-version' || shown.code === 'idempotency-key-reused') {
      setOutdated(true)
      setProblem({ fields: {}, text: ct('change.outdated') })
      onOutdated()
    } else {
      setProblem({ fields: shown.fields, text: shown.text })
    }
    return shown.code
  }

  const lookAgain = async (look: NonNullable<Attempt['look']>) => {
    const seen = await look()
    setImpact(seen)
    setAgreed(false)
    return seen
  }

  const submit = async ({ missing = {}, look, send }: Attempt) => {
    setProblem({ fields: missing, text: null })
    if (Object.keys(missing).length > 0) return
    setBusy(true)
    try {
      if (look && !impact && needsALook(await lookAgain(look))) return
      key.current ??= crypto.randomUUID()
      await send({ version: opened, key: key.current, agreed: impact?.affected })
      onSaved()
    } catch (error) {
      if (failed(error) === 'appointments-affected' && look) {
        await lookAgain(look).then(
          () => setProblem({ fields: {}, text: ct('impact.changed') }),
          (again: unknown) => {
            setImpact(null)
            failed(again)
          },
        )
      }
    } finally {
      setBusy(false)
    }
  }

  return { busy, ...problem, outdated, impact, agreed, setAgreed, edited: () => setImpact(null), submit }
}
