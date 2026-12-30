import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { t } from '../../../i18n/i18n.ts'
import type { WizardStart } from './renewalUrl.ts'
import { useRenewalStart } from './useRenewalStart.ts'
import { useMedicalRequestForm } from './wizard/MedicalRequestFormContext.ts'

const text = (key: string, options?: Record<string, unknown>) => t(`medicalRequests.create.renewal.${key}`, options)

/** Says what the request was started with, while it isn't saved yet: a medical record to renew, or only a crew member. */
export function RenewalNotice({ from }: { from: WizardStart }) {
  const { draft, errors, renewal, setRenewal, setErrors, values } = useMedicalRequestForm()
  const start = useRenewalStart(from)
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
  if (from.kind === 'for') {
    return values.crewMember?.id === from.crewId ? (
      <InfoCallout tone="info">
        <p>{text(from.certificate ? 'startedCertificate' : 'started')}</p>
      </InfoCallout>
    ) : null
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
