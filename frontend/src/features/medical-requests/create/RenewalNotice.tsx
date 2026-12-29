import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { t } from '../../../i18n/i18n.ts'
import { useRenewalStart } from './useRenewalStart.ts'
import { useMedicalRequestForm } from './wizard/MedicalRequestFormContext.ts'

const text = (key: string, options?: Record<string, unknown>) => t(`medicalRequests.create.renewal.${key}`, options)

/** Says that the request renews a medical record, while it isn't saved yet. */
export function RenewalNotice({ crewId }: { crewId: number }) {
  const { draft, errors, renewal, setRenewal, setErrors, values } = useMedicalRequestForm()
  const start = useRenewalStart(crewId)
  if (draft) return null
  if (start.busy) return <p role="status">{text('loading')}</p>
  if (start.error) {
    return (
      <InfoCallout tone="warning">
        <p>{text('failed', { message: start.error })}</p>
        <button type="button" className="button button--small" onClick={start.retry}>
          {text('retry')}
        </button>
      </InfoCallout>
    )
  }
  if (!renewal || values.crewMember?.id !== renewal.crewId) return null
  const refused = errors.renewsRecordId?.[0]
  return refused ? (
    <InfoCallout tone="danger">
      <p role="alert">{refused}</p>
      <button
        type="button"
        className="button button--small"
        onClick={() => {
          setRenewal(null)
          setErrors({ ...errors, renewsRecordId: undefined })
        }}
      >
        {text('unlink')}
      </button>
    </InfoCallout>
  ) : (
    <InfoCallout tone="info">
      <p>{text('linked')}</p>
    </InfoCallout>
  )
}
