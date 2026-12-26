import { ClipboardCheck, Download, Eye, Lock, ShieldCheck } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import {
  clearanceLabel,
  clearanceTone,
  finalResultStatusLabel,
  medicalResultLabel,
  medicalResultTone,
  procedureStatusLabel,
  procedureStatusTone,
  resultStatusLabel,
  resultStatusTone,
} from '../statusConfig.ts'
import {
  isRestrictedResults,
  type ExaminationResult,
  type ExaminationResults,
  type MedicalResult,
  type ReadableStageDocument,
  type ResultsClearanceDetails,
} from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { useDocumentViewer } from './useDocumentViewer.tsx'

// The Results & Clearance stage's cards (medical-request-detail.md, section 12.3 and R3).

/** "1 year", "18 months": the validity period after Valid Until. */
function periodText(months: number): string {
  const text = (key: string, count: number) => dt(`overview.resultsClearance.${key}`, { count })
  return months % 12 === 0 ? text('years', months / 12) : text('months', months)
}

type ResultsClearanceDetailsCardProps = {
  requestId: number
  details: ResultsClearanceDetails
  /** The readable stage documents, to find the linked clearance certificate for View and Download. */
  documents: ReadableStageDocument[]
  service: RequestDetailService
  /** Leaves out the certificate, where the documents aren't loaded (the Team Requests preview). */
  compact?: boolean
}

/**
 * Results & Clearance Details: the clinic, exam date and release time for every viewer. The outcome, Valid Until and
 * the certificate only when the server sent them (view-clearance or clinical access); the restriction summary only
 * with clinical access, otherwise "Restrictions apply". Nothing the viewer may not see reaches the browser (R3).
 */
export function ResultsClearanceDetailsCard({ requestId, details, documents, service, compact = false }: ResultsClearanceDetailsCardProps) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.resultsClearance.${key}`, options)
  const fileText = (key: string, options?: Record<string, unknown>) => dt(`overview.documents.${key}`, options)
  const viewer = useDocumentViewer(requestId, service)
  const clinic = details.clinic
  const address = clinic ? [clinic.address, clinic.city].filter(Boolean).join(', ') : ''
  const certificate =
    details.certificateDocumentId !== undefined ? documents.find((document) => document.id === details.certificateDocumentId) : undefined
  const restricted = details.outcomeRestricted === true
  const withRestrictions = details.medicalResult === 'FitWithRestrictions'

  const outcomeRows = restricted
    ? []
    : [
        {
          id: 'medical-result',
          label: text('medicalResult'),
          value: details.medicalResult ? (
            <StatusBadge label={medicalResultLabel(details.medicalResult)} tone={medicalResultTone(details.medicalResult)} />
          ) : null,
        },
        {
          id: 'clearance',
          label: text('clearance'),
          value: details.clearance ? <StatusBadge label={clearanceLabel(details.clearance)} tone={clearanceTone(details.clearance)} /> : null,
        },
        ...(details.validUntil
          ? [
              {
                id: 'valid-until',
                label: text('validUntil'),
                value:
                  details.validityMonths !== undefined
                    ? text('validUntilValue', { date: formatDate(details.validUntil), period: periodText(details.validityMonths) })
                    : formatDate(details.validUntil),
              },
            ]
          : []),
        ...(withRestrictions
          ? [
              {
                id: 'restrictions',
                label: text('restrictions'),
                value: details.restrictionSummary ? (
                  <span className="results-card__restrictions">{details.restrictionSummary}</span>
                ) : (
                  text('restrictionsApply')
                ),
              },
            ]
          : []),
      ]

  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<ShieldCheck size={18} aria-hidden="true" />}
      rows={[
        { id: 'clinic', label: text('clinic'), value: clinic?.name },
        { id: 'address', label: text('address'), value: address },
        { id: 'exam-date', label: text('examDate'), value: details.examDate ? formatDate(details.examDate) : null },
        { id: 'released', label: text('releasedAt'), value: <time dateTime={details.releasedAt}>{formatMoment(details.releasedAt)}</time> },
        ...outcomeRows,
      ]}
      footer={
        restricted ? (
          <InfoCallout tone="info">
            <p>{text('outcomeRestricted')}</p>
          </InfoCallout>
        ) : compact ? undefined : certificate ? (
          <div className="results-card__footer print-hidden">
            <button
              type="button"
              className="button button--small"
              onClick={() => viewer.view(certificate)}
              aria-label={fileText('view', { name: certificate.fileName })}
            >
              <Eye size={14} aria-hidden="true" />
              {text('viewClearance')}
            </button>
            <button
              type="button"
              className="button button--small button--primary"
              onClick={() => void viewer.download(certificate)}
              aria-label={fileText('download', { name: certificate.fileName })}
            >
              <Download size={14} aria-hidden="true" />
              {text('downloadClearance')}
            </button>
            {viewer.downloadError ? (
              <p className="request-overview__error" role="alert">
                {viewer.downloadError}
              </p>
            ) : null}
            {viewer.dialog}
          </div>
        ) : details.clearance === 'Cleared' || details.clearance === 'ConditionallyCleared' ? (
          <p className="request-overview__empty">{text('noCertificate')}</p>
        ) : undefined
      }
    />
  )
}

/** The evaluation's result code is the medical result's (R4): fit-to-work, fit-with-restrictions, … */
const EVALUATION_CODES: Record<string, MedicalResult> = {
  'fit-to-work': 'FitToWork',
  'fit-with-restrictions': 'FitWithRestrictions',
  unfit: 'Unfit',
  'pending-further-evaluation': 'PendingFurtherEvaluation',
}

function resultText(result: ExaminationResult): string {
  if (result.kind === 'Evaluation' && result.resultCode) {
    const medical = EVALUATION_CODES[result.resultCode]
    return medical ? medicalResultLabel(medical) : result.resultCode
  }
  return result.resultName ?? result.resultCode ?? dt('overview.examinationResults.noResult')
}

/**
 * Medical Examination Results: each test's coded result and Cleared or Flagged, never a value (R4). Waived and Not
 * Required tests show that status instead. Without clinical access the server sends only `restricted`, and the card
 * says so (R3). `final`: the Medical Examination Summary of a finalized request, where Cleared reads Passed (F12).
 */
export function ExaminationResultsCard({ results, final = false }: { results: ExaminationResults; final?: boolean }) {
  const text = (key: string) => dt(`overview.examinationResults.${key}`)
  return (
    <Panel title={final ? text('summaryTitle') : text('title')} icon={<ClipboardCheck size={18} aria-hidden="true" />}>
      {isRestrictedResults(results) ? (
        <p className="results-card__restricted">
          <Lock size={16} aria-hidden="true" />
          {text('restricted')}
        </p>
      ) : results.procedures.length === 0 ? (
        <p className="request-overview__empty">{text('none')}</p>
      ) : (
        <ul className="procedure-list" aria-label={text('listLabel')}>
          {results.procedures.map((result) => (
            <li key={result.id} className="procedure-list__item">
              <span className="procedure-list__text">
                <span className="procedure-list__name">{result.name}</span>
                <span className="procedure-list__detail">
                  {result.kind === 'Evaluation' ? `${text('overall')}: ${resultText(result)}` : result.status === 'Completed' ? resultText(result) : null}
                </span>
              </span>
              {result.status === 'Completed' && result.resultStatus ? (
                <StatusBadge
                  label={final ? finalResultStatusLabel(result.resultStatus) : resultStatusLabel(result.resultStatus)}
                  tone={resultStatusTone(result.resultStatus)}
                />
              ) : (
                <StatusBadge label={procedureStatusLabel(result.status)} tone={procedureStatusTone(result.status)} />
              )}
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
