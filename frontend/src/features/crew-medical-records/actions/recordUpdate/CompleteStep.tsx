import { ArrowLeft, CalendarPlus, Check, Printer, RotateCcw } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { DataTable } from '../../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { KeyValueCard } from '../../../../components/layout/KeyValueCard.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist } from '../../../../components/StatusChecklist.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { formatDate } from '../../../../utils/format.ts'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import type { WizardOptions } from '../../create/types.ts'
import { READINESS_TONES } from '../../create/wizardText.ts'
import { codeText, COMPLIANCE_TONES, rt } from '../../hub/recordsText.ts'
import type { RecordUpdatesService } from '../../services/recordUpdates.ts'
import type { ComplianceResult } from '../../types.ts'
import { DecisionDialog, type Decision } from './DecisionDialog.tsx'
import { NextReviewDialog } from './NextReviewDialog.tsx'
import { UpdateCrewCard } from './RequestDetailsStep.tsx'
import { Changes } from './ReviewSubmitStep.tsx'
import type { RecordUpdate, UpdateDocument } from './types.ts'
import { UpdateChecks } from './UpdateChecks.tsx'
import { isExam, upt } from './updateForm.ts'
import { requestRows, UPDATE_STATUS_TONES } from './updateText.ts'

type CompleteStepProps = {
  update: RecordUpdate
  options: WizardOptions | null
  service: RecordUpdatesService
  /** The viewer's name: only the author can start again from a closed update. */
  viewer: string
  canSetReview: boolean
  canStart: boolean
  /** The user has just submitted or decided it, so the page goes to what came of it. */
  announce?: boolean
  onChanged: (update: RecordUpdate) => void
  onView: (document: UpdateDocument) => void
}

/** An update after it was submitted: what it did or waits for, for its author, its approver and whoever edits records. */
export function CompleteStep({ update, options, service, viewer, canSetReview, canStart, announce = false, onChanged, onView }: CompleteStepProps) {
  const [deciding, setDeciding] = useState<Decision | null>(null)
  const [reviewing, setReviewing] = useState(false)
  const [note, setNote] = useState<string | null>(null)
  const { crew, approval, crewStatus } = update
  const applied = update.status === 'applied'
  const recordPath = appPaths.crewRecordInList(crew.crewId, crew.employeeNumber)
  const own = canStart && update.createdByName === viewer
  const field = (name: string) => update.fields.find((item) => item.field === name)?.updated ?? null
  const day = (value: string | null) => (value ? formatDate(value) : null)
  const review = update.nextReview

  const outcome = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (announce) {
      outcome.current?.focus({ preventScroll: true })
      outcome.current?.scrollIntoView({ block: 'center' })
    }
  }, [announce])

  return (
    <div className="record-update__result">
      <div ref={outcome} tabIndex={-1} className="record-update__outcome">
        <Outcome update={update} />
      </div>
      {approval?.canDecide ? (
        <InfoCallout tone={approval.overdue || update.stale ? 'warning' : 'info'} title={upt('decide.title')} className="print-hidden">
          <p>{upt(update.stale ? 'decide.stale' : 'decide.text')}</p>
          {approval.dueAt ? <p>{approval.overdue ? upt('decide.overdue') : upt('decide.due', { due: formatMoment(approval.dueAt) })}</p> : null}
          <div className="record-wizard__buttons">
            {update.stale ? null : (
              <button type="button" className="button button--primary" onClick={() => setDeciding('approve')}>
                {upt('decide.approve')}
              </button>
            )}
            <button type="button" className="button button--danger" onClick={() => setDeciding('reject')}>
              {upt('decide.reject')}
            </button>
          </div>
        </InfoCallout>
      ) : null}
      {note ? (
        <p role="status" className="hub__note">
          {note}
        </p>
      ) : null}

      <div className="record-wizard__cards">
        <KeyValueCard
          title={upt('complete.transaction')}
          rows={[
            { id: 'number', label: upt('complete.requestId'), value: update.number },
            { id: 'by', label: upt(applied ? 'complete.updatedBy' : 'complete.requestedBy'), value: update.createdByName },
            ...(applied && approval?.decidedByName ? [{ id: 'approvedBy', label: upt('complete.approvedBy'), value: approval.decidedByName }] : []),
            { id: 'at', label: upt('complete.dateTime'), value: formatMoment((applied ? update.closedAt : null) ?? update.submittedAt ?? '') },
            { id: 'status', label: upt('complete.status'), value: <StatusBadge label={upt(`statuses.${update.status}`)} tone={UPDATE_STATUS_TONES[update.status]} /> },
            ...(update.recordNumber ? [{ id: 'recordNumber', label: upt('complete.recordNumber'), value: update.recordNumber }] : []),
            ...requestRows(update),
            ...(approval?.note ? [{ id: 'note', label: upt('decide.noteLabel'), value: approval.note }] : []),
          ]}
        />
        {applied ? <Done update={update} /> : <UpdateChecksOrNothing update={update} options={options} />}
      </div>

      <Panel title={upt('review.changes')}>
        <Changes update={update} options={options} />
      </Panel>

      <h2 className="record-wizard__heading">{upt(applied ? 'complete.summary' : 'complete.currentSummary')}</h2>
      <UpdateCrewCard crew={crew} status={crewStatus?.medicalStatus ?? null} />
      <Panel title={upt('complete.uploaded')}>
        <DataTable
          rows={update.documents}
          rowKey={(item) => item.id}
          caption={upt('complete.uploaded')}
          empty={<p>{upt('review.noDocuments')}</p>}
          columns={[
            { id: 'type', header: upt('documents.columns.type'), primary: true, cell: (item) => (item.ofCertificate ? upt('documents.certificateFile') : item.documentType) },
            { id: 'file', header: upt('documents.columns.file'), cell: (item) => item.fileName },
            { id: 'status', header: upt('documents.columns.status'), cell: () => <Verification update={update} /> },
            {
              id: 'action',
              header: upt('documents.columns.action'),
              className: 'print-hidden',
              cell: (item) => (
                <button type="button" className="button button--small" onClick={() => onView(item)}>
                  {upt('documents.view')}
                  <span className="visually-hidden"> {item.fileName}</span>
                </button>
              ),
            },
          ]}
        />
      </Panel>
      <div className="record-wizard__cards">
        <KeyValueCard
          title={upt('complete.readiness')}
          emptyValue={rt('none')}
          rows={[
            {
              id: 'readiness',
              label: upt('complete.readiness'),
              value: crewStatus ? <StatusBadge label={codeText('create.readiness', crewStatus.readiness)} tone={READINESS_TONES[crewStatus.readiness] ?? 'neutral'} /> : null,
            },
            {
              id: 'compliance',
              label: upt('complete.compliance'),
              value: crewStatus ? <StatusBadge label={codeText('compliance', crewStatus.compliance)} tone={COMPLIANCE_TONES[crewStatus.compliance as ComplianceResult] ?? 'neutral'} /> : null,
            },
          ]}
          footer={update.readinessReason ? <p>{codeText('actions.update.complete.reasons', update.readinessReason)}</p> : undefined}
        />
        <KeyValueCard
          title={upt('complete.keyDates')}
          emptyValue={rt('none')}
          rows={[
            ...(isExam(update)
              ? [{ id: 'exam', label: upt('fields.examDate'), value: day(field('examDate')) }]
              : [
                  { id: 'issued', label: upt('fields.issuedOn'), value: day(field('issuedOn')) },
                  { id: 'expires', label: upt('fields.expiresOn'), value: day(field('expiresOn')) },
                ]),
            {
              id: 'review',
              label: upt('complete.nextReview'),
              value: review?.date ? (
                <>
                  {formatDate(review.date)} {review.due ? <StatusBadge label={upt('complete.due')} tone="warning" /> : null}
                </>
              ) : (
                upt('complete.notSet')
              ),
            },
          ]}
        />
      </div>
      <p className="print-only">{upt('complete.confidential')}</p>

      <div className="record-wizard__buttons print-hidden">
        <button type="button" className="button" onClick={() => navigate(recordPath)}>
          <ArrowLeft size={16} aria-hidden="true" />
          {upt('complete.back')}
        </button>
        {own && (update.status === 'rejected' || update.status === 'withdrawn') ? (
          <button type="button" className="button" onClick={() => navigate(appPaths.crewRecordUpdateNew({ crewId: crew.crewId, fromId: update.id }))}>
            <RotateCcw size={16} aria-hidden="true" />
            {upt('complete.again')}
          </button>
        ) : null}
        {canStart ? (
          <button type="button" className="button" onClick={() => navigate(appPaths.crewRecordUpdateNew({ crewId: crew.crewId }))}>
            {upt('complete.another')}
          </button>
        ) : null}
        {update.canWithdraw ? (
          <button type="button" className="button" onClick={() => setDeciding('withdraw')}>
            {upt('decide.withdraw')}
          </button>
        ) : null}
        <button type="button" className="button" onClick={() => window.print()}>
          <Printer size={16} aria-hidden="true" />
          {upt('complete.print')}
        </button>
        {canSetReview ? (
          <button type="button" className="button" onClick={() => setReviewing(true)}>
            <CalendarPlus size={16} aria-hidden="true" />
            {upt('complete.setReview')}
          </button>
        ) : null}
        <button type="button" className="button button--primary" onClick={() => navigate(appPaths.crewRecords)}>
          <Check size={16} aria-hidden="true" />
          {upt('complete.finish')}
        </button>
      </div>

      {deciding ? (
        <DecisionDialog
          decision={deciding}
          update={update}
          service={service}
          onClose={() => setDeciding(null)}
          onDone={(next) => {
            setDeciding(null)
            onChanged(next)
          }}
        />
      ) : null}
      {reviewing ? (
        <NextReviewDialog
          crew={crew}
          review={review}
          service={service}
          onClose={() => setReviewing(false)}
          onSaved={(saved, text) => {
            setReviewing(false)
            setNote(text)
            onChanged({ ...update, nextReview: saved })
          }}
        />
      ) : null}
    </div>
  )
}

function Outcome({ update }: { update: RecordUpdate }) {
  const { approval } = update
  switch (update.status) {
    case 'applied':
      return <SuccessBanner title={upt('complete.applied')} message={upt('complete.appliedText')} />
    case 'rejected':
      return (
        <InfoCallout tone="danger" title={upt('complete.rejected')}>
          <p>{upt('complete.rejectedText', { reason: approval?.reasonName ?? rt('none'), by: approval?.decidedByName ?? rt('none'), date: approval?.decidedAt ? formatMoment(approval.decidedAt) : '' })}</p>
        </InfoCallout>
      )
    case 'withdrawn':
      return (
        <InfoCallout tone="info" title={upt('complete.withdrawn')}>
          <p>{upt('complete.withdrawnText')}</p>
        </InfoCallout>
      )
    default:
      // The approver reads what is asked of them instead.
      return approval?.canDecide ? null : (
        <SuccessBanner title={upt('complete.pending')} message={approval?.dueAt ? upt('complete.pendingDue', { due: formatMoment(approval.dueAt) }) : upt('complete.pendingText')} />
      )
  }
}

function Verification({ update }: { update: RecordUpdate }) {
  if (update.verifiedByName) return <StatusBadge label={upt('complete.verifiedBy', { name: update.verifiedByName })} tone="success" />
  return <StatusBadge label={upt(update.status === 'pending-approval' ? 'complete.awaitsVerification' : 'complete.notVerified')} tone="neutral" />
}

function UpdateChecksOrNothing({ update, options }: { update: RecordUpdate; options: WizardOptions | null }) {
  return update.status === 'pending-approval' ? <UpdateChecks update={update} options={options} withDocuments /> : null
}

function Done({ update }: { update: RecordUpdate }) {
  const compliance = update.crewStatus?.compliance
  const compliant = compliance === 'compliant'
  return (
    <Panel title={upt('complete.checklist')}>
      <StatusChecklist
        label={upt('complete.checklist')}
        statusText={{ passed: upt('complete.done'), failed: upt('complete.attention'), warning: upt('complete.attention') }}
        items={[
          { id: 'updated', label: upt('complete.items.updated'), status: 'passed' },
          { id: 'documents', label: upt(update.documents.length > 0 ? 'complete.items.documents' : 'complete.items.noDocuments'), status: 'passed' },
          ...(compliance
            ? [
                {
                  id: 'compliance',
                  label: compliant ? upt('complete.items.compliant') : upt('complete.items.notCompliant', { result: codeText('compliance', compliance) }),
                  status: compliant ? ('passed' as const) : ('warning' as const),
                },
              ]
            : []),
          { id: 'audit', label: upt('complete.items.audit'), status: 'passed' },
        ]}
      />
    </Panel>
  )
}
