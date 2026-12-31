import { SearchCheck } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { TextField } from '../../../../../components/form/TextField.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { PageHeader } from '../../../../../components/layout/PageHeader.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { hasText } from '../../../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../../medical-requests/create/format.ts'
import { ApiProblem } from '../../../../medical-requests/services/http.ts'
import { useKept } from '../../../../medical-requests/tracking/hub/useKept.ts'
import type { FieldErrors } from '../../../../medical-requests/types/medicalRequest.ts'
import { rt } from '../../../hub/recordsText.ts'
import { apiDeploymentClearancesService, type DeploymentClearancesService } from '../../../services/deploymentClearances.ts'
import { clearanceFieldErrors, clearanceProblem, clt, dayText } from '../clearanceText.ts'
import type { Verification } from '../types.ts'
import '../../../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../../../create/CreateMedicalRecordWizard.css'
import '../deploymentClearance.css'

type Answer = { kind: 'found'; value: Verification } | { kind: 'none' } | { kind: 'failed'; text: string } | null

type ClearanceVerificationPageProps = { clearanceId: number | null; service?: DeploymentClearancesService }

/**
 * `/crew-medical-records/verify` (E6): whether a printed clearance or summary is one of ours, and whether it holds now.
 * With `?clearance=` it answers for the clearance of a notice, without its code. It never says why one stopped.
 */
export function ClearanceVerificationPage({ clearanceId, service = apiDeploymentClearancesService }: ClearanceVerificationPageProps) {
  return (
    <div className="hub">
      <PageHeader title={clt('verify.title')} icon={<SearchCheck size={24} aria-hidden="true" />} meta={<p className="hub__muted">{clt('verify.subtitle')}</p>} />
      {clearanceId === null ? <VerifyForm service={service} /> : <NoticeResult id={clearanceId} service={service} />}
    </div>
  )
}

function NoticeResult({ id, service }: { id: number; service: DeploymentClearancesService }) {
  const { value, error, retry } = useKept(`verification-${id}`, (signal) => service.verification(id, signal))
  return (
    <div className="verify__result">
      {error ? (
        <InfoCallout tone="danger" title={clt('loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : value ? (
        <VerificationResult value={value} />
      ) : (
        <p role="status">{clt('verify.loading')}</p>
      )}
      <div className="record-wizard__buttons">
        <button type="button" className="button" onClick={() => navigate(appPaths.crewVerify())}>
          {clt('verify.another')}
        </button>
      </div>
    </div>
  )
}

function VerifyForm({ service }: { service: DeploymentClearancesService }) {
  const [number, setNumber] = useState('')
  const [code, setCode] = useState('')
  const [errors, setErrors] = useState<FieldErrors>({})
  const [busy, setBusy] = useState(false)
  const [answer, setAnswer] = useState<Answer>(null)

  /** An answer never stands beside a number it isn't about. */
  const typed = (set: (value: string) => void) => (value: string) => {
    set(value)
    setErrors({})
    setAnswer(null)
  }
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const missing = { ...(number.trim() ? {} : { number: [clt('verify.numberMissing')] }), ...(code.trim() ? {} : { code: [clt('verify.codeMissing')] }) }
    setErrors(missing)
    setAnswer(null)
    if (Object.keys(missing).length > 0) return
    setBusy(true)
    try {
      setAnswer({ kind: 'found', value: await service.verify(number.trim(), code.trim()) })
    } catch (error) {
      const fields = clearanceFieldErrors(error)
      if (fields) setErrors(fields)
      else if (error instanceof ApiProblem && error.kind === 'not-found') setAnswer({ kind: 'none' })
      else setAnswer({ kind: 'failed', text: error instanceof ApiProblem && error.status === 429 ? clt('verify.tooMany') : clearanceProblem(error).text })
    }
    setBusy(false)
  }

  return (
    <>
      <Panel title={clt('verify.formTitle')}>
        <form className="verify__form" noValidate onSubmit={(event) => void submit(event)}>
          <TextField id="number" label={clt('verify.number')} required requiredText={clt('required')} maxLength={30} autoComplete="off" disabled={busy} hint={clt('verify.numberHint')} value={number} onChange={typed(setNumber)} error={errors.number?.[0]} />
          <TextField id="code" label={clt('verify.code')} required requiredText={clt('required')} maxLength={40} autoComplete="off" disabled={busy} hint={clt('verify.codeHint')} value={code} onChange={typed(setCode)} error={errors.code?.[0]} />
          <button type="submit" className="button button--primary" disabled={busy} aria-busy={busy || undefined}>
            {clt(busy ? 'verify.busy' : 'verify.submit')}
          </button>
        </form>
      </Panel>
      <div role="status" className="verify__result">
        {answer?.kind === 'found' ? (
          <VerificationResult value={answer.value} />
        ) : answer?.kind === 'none' ? (
          <InfoCallout tone="danger" title={clt('verify.noMatch')}>
            <p>{clt('verify.noMatchText')}</p>
          </InfoCallout>
        ) : answer ? (
          <InfoCallout tone="warning">
            <p>{answer.text}</p>
          </InfoCallout>
        ) : null}
      </div>
    </>
  )
}

export function VerificationResult({ value }: { value: Verification }) {
  const summary = value.kind === 'summary'
  // A state this screen doesn't know is never shown as a good one.
  const validity = value.validity && hasText(`crewMedicalRecords.actions.clearance.verify.clearance.${value.validity}`) ? value.validity : 'not-valid'
  const tone = summary || validity === 'not-yet-valid' ? 'info' : validity === 'valid' ? 'success' : 'danger'
  return (
    <Panel title={clt('verify.result')}>
      <InfoCallout tone={tone} title={summary ? clt('verify.summary', { date: formatMoment(value.issuedAt) }) : clt(`verify.clearance.${validity}`)}>
        <p>{summary ? clt('verify.summaryText') : clt(`verify.clearanceText.${validity}`, { from: dayText(value.validFrom), until: dayText(value.validUntil) })}</p>
      </InfoCallout>
      <p>{clt('verify.compare')}</p>
      <KeyValueList
        emptyValue={rt('none')}
        rows={[
          { id: 'number', label: clt('verify.number'), value: value.number },
          { id: 'name', label: clt('preview.name'), value: value.crewName },
          { id: 'id', label: clt('preview.crewId'), value: value.employeeNumber },
          ...(summary
            ? []
            : [
                { id: 'vessel', label: clt('deployment.vessel'), value: value.vessel },
                { id: 'from', label: clt('details.validFrom'), value: dayText(value.validFrom) },
                { id: 'until', label: clt('details.validUntil'), value: dayText(value.validUntil) },
              ]),
          { id: 'issued', label: clt(summary ? 'verify.generated' : 'verify.issued'), value: formatMoment(value.issuedAt) },
        ]}
      />
    </Panel>
  )
}
