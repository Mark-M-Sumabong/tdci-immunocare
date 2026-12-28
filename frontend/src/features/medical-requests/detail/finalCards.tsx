import { BadgeCheck, Download, Eye } from 'lucide-react'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { finalStatusLabel, finalStatusTone, readinessLabel, readinessTone } from '../statusConfig.ts'
import type { FinalDetails, ReadableStageDocument } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { useDocumentViewer } from './useDocumentViewer.tsx'

// The Fit-to-Work / Final stage's cards (medical-request-detail.md, section 13, F8, F10).

/** "1 year", "18 months": the validity period after Valid Until. */
function periodText(months: number): string {
  const text = (key: string, count: number) => dt(`overview.resultsClearance.${key}`, { count })
  return months % 12 === 0 ? text('years', months / 12) : text('months', months)
}

type FinalDetailsCardProps = {
  requestId: number
  details: FinalDetails
  /** The readable documents, to find the clearance certificate for View Certificate and Download Clearance. */
  documents: ReadableStageDocument[]
  service: RequestDetailService
  /** Leaves out the certificate, where the documents aren't loaded (the Team Requests preview). */
  compact?: boolean
}

/**
 * Fit-to-Work / Final Details. When, by whom and to which team for every viewer, with the closing note. The final
 * status, clearance type, Cleared On (Decided On when not cleared), Valid Until, readiness (Expired once Valid Until
 * has passed) and the certificate only when the server sent them (view-clearance or clinical access); otherwise "shown
 * to authorized users only".
 * Never the restriction summary (F8).
 */
export function FinalDetailsCard({ requestId, details, documents, service, compact = false }: FinalDetailsCardProps) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.finalDetails.${key}`, options)
  const fileText = (key: string, options?: Record<string, unknown>) => dt(`overview.documents.${key}`, options)
  const viewer = useDocumentViewer(requestId, service)
  const restricted = details.outcomeRestricted === true
  const certificate =
    details.certificateDocumentId !== undefined ? documents.find((document) => document.id === details.certificateDocumentId) : undefined

  const outcomeRows = restricted
    ? []
    : [
        {
          id: 'final-status',
          label: text('finalStatus'),
          value: details.finalStatus ? (
            <StatusBadge label={finalStatusLabel(details.finalStatus)} tone={finalStatusTone(details.finalStatus)} />
          ) : null,
        },
        { id: 'clearance-type', label: text('clearanceType'), value: details.clearanceType },
        {
          id: 'cleared-on',
          label: text(details.finalStatus === 'not-cleared' ? 'decidedOn' : 'clearedOn'),
          value: details.clearedOn ? <time dateTime={details.clearedOn}>{formatMoment(details.clearedOn)}</time> : null,
        },
        ...(details.validUntil
          ? [
              {
                id: 'valid-until',
                label: text('validUntil'),
                value:
                  details.validityMonths !== undefined
                    ? dt('overview.resultsClearance.validUntilValue', {
                        date: formatDate(details.validUntil),
                        period: periodText(details.validityMonths),
                      })
                    : formatDate(details.validUntil),
              },
            ]
          : []),
        {
          id: 'readiness',
          label: text('readiness'),
          value: details.readiness ? <StatusBadge label={readinessLabel(details.readiness)} tone={readinessTone(details.readiness)} /> : null,
        },
        ...(details.disposition ? [{ id: 'disposition', label: text('disposition'), value: details.disposition }] : []),
      ]

  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<BadgeCheck size={18} aria-hidden="true" />}
      rows={[
        ...outcomeRows,
        { id: 'next-step', label: text('nextStep'), value: details.receivingTeam },
        { id: 'finalized-on', label: text('finalizedOn'), value: <time dateTime={details.finalizedAt}>{formatMoment(details.finalizedAt)}</time> },
        { id: 'finalized-by', label: text('finalizedBy'), value: details.finalizedBy },
        ...(details.closingNote ? [{ id: 'closing-note', label: text('closingNote'), value: details.closingNote }] : []),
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
              className="button button--small button--primary"
              onClick={() => void viewer.download(certificate)}
              aria-label={fileText('download', { name: certificate.fileName })}
            >
              <Download size={14} aria-hidden="true" />
              {dt('overview.resultsClearance.downloadClearance')}
            </button>
            <button
              type="button"
              className="button button--small"
              onClick={() => viewer.view(certificate)}
              aria-label={fileText('view', { name: certificate.fileName })}
            >
              <Eye size={14} aria-hidden="true" />
              {text('viewCertificate')}
            </button>
            {viewer.downloadError ? (
              <p className="request-overview__error" role="alert">
                {viewer.downloadError}
              </p>
            ) : null}
            {viewer.dialog}
          </div>
        ) : details.finalStatus === 'cleared' || details.finalStatus === 'cleared-with-restrictions' ? (
          <p className="request-overview__empty">{dt('overview.resultsClearance.noCertificate')}</p>
        ) : undefined
      }
    />
  )
}
