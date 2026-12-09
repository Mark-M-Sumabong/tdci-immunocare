import { useRef, useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { fromZonedInputValue } from '../../../utils/zonedDateTime.ts'
import { formatDate, formatTime } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { ClinicScheduleDetails, DecisionResult } from '../types/requestDetail.ts'
import { clinicZone, et, nowInZone } from './examinationShared.ts'
import { classifyCommandProblem, st } from './scheduleDialogShared.ts'

type CheckInDialogProps = {
  requestId: number
  requestNumber: string
  version: number
  /** The confirmed appointment, from the Overview. */
  schedule: ClinicScheduleDetails
  service: RequestDetailService
  onClose: () => void
  onCheckedIn: (result: DecisionResult) => void
  onChanged: () => void
}

/**
 * Check In (M3): the crew member arrived at the clinic, which starts the medical examination. The time is on the
 * clinic's clock and defaults to now; left as it is, the server records its own "now", so a slow form doesn't move
 * the time. Changed, it records a late entry: not in the future and not before the appointment day. Same key rules
 * as the scheduling dialogs: the key is kept after no answer, so a retry can't check in twice.
 */
export function CheckInDialog({ requestId, requestNumber, version, schedule, service, onClose, onCheckedIn, onChanged }: CheckInDialogProps) {
  const zone = clinicZone(schedule.timeZoneId)
  const [initial] = useState(() => nowInZone(zone))
  const [value, setValue] = useState(initial)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldError, setFieldError] = useState<string | undefined>(undefined)
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)
  const earliest = schedule.appointmentDate ? `${schedule.appointmentDate}T00:00` : undefined

  const submit = async () => {
    if (running.current) {
      return
    }
    const now = nowInZone(zone)
    const problem =
      value === ''
        ? et('checkIn.required')
        : value > now
          ? et('checkIn.future')
          : earliest && value < earliest
            ? et('checkIn.beforeAppointment', { date: formatDate(schedule.appointmentDate!) })
            : undefined
    // Unchanged: the server's own now.
    const checkedInAt = value === initial ? null : fromZonedInputValue(value, zone)
    if (problem || (value !== initial && checkedInAt === null)) {
      setFieldError(problem ?? et('checkIn.required'))
      return
    }
    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldError(undefined)
    try {
      const result = await service.checkIn(requestId, { version, checkedInAt }, key)
      pendingKey.current = null
      onCheckedIn(result)
    } catch (failure: unknown) {
      const outcome = classifyCommandProblem(failure, ['checkedInAt'])
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldError(outcome.fieldErrors.checkedInAt)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return (
    <FormDialog
      title={et('checkIn.title', { number: requestNumber })}
      description={<p>{et('checkIn.description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={et('checkIn.submit')}
      busyLabel={et('checkIn.busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
    >
      <div className="schedule-dialog">
        {schedule.clinic && schedule.appointmentDate ? (
          <p className="schedule-dialog__clinic">
            {et('checkIn.appointment', {
              clinic: schedule.clinic.name,
              date: formatDate(schedule.appointmentDate),
              time: schedule.appointmentStartTime ? formatTime(schedule.appointmentStartTime) : '',
            })}
          </p>
        ) : null}
        <TextField
          type="datetime-local"
          label={et('checkIn.at')}
          name="checkedInAt"
          value={value}
          onChange={(next) => {
            setValue(next)
            setFieldError(undefined)
          }}
          min={earliest}
          max={nowInZone(zone)}
          required
          requiredText={st('required')}
          hint={`${et('timeHint', { zone })} ${et('checkIn.atHint')}`}
          error={fieldError}
          disabled={busy}
        />
      </div>
    </FormDialog>
  )
}
