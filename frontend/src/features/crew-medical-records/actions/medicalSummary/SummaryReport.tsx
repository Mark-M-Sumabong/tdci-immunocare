import { Activity, CalendarClock, ClipboardList, FileBadge, FileText, HeartPulse, Lightbulb, Paperclip, ShieldCheck, Syringe } from 'lucide-react'
import type { ReactNode } from 'react'
import type { DataColumn } from '../../../../components/data/DataTable.tsx'
import { DataTableCard } from '../../../../components/data/DataTableCard.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { EntitySummaryStrip, InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { KeyValueCard, KeyValueList, type KeyValueRow } from '../../../../components/layout/KeyValueCard.tsx'
import { HorizontalWorkflowTracker } from '../../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist } from '../../../../components/StatusChecklist.tsx'
import { crewInitials } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import { CERTIFICATE_TONES, codeText, COMPLIANCE_TONES, MEDICAL_STATUS_TONES, purposeText, rt } from '../../hub/recordsText.ts'
import type { CertificateStatus, ComplianceResult, MedicalStatus } from '../../types.ts'
import { SummaryInsights } from './SummaryInsights.tsx'
import { actionText, assessmentText, dateText, dueText, isFlagged, periodText, readyText, readyTone, st } from './summaryText.ts'
import type { SummaryAssessment, SummaryAttachment, SummaryCertificate, SummaryContent, SummaryExam, SummaryHistoryEntry, SummarySection } from './types.ts'

const medicalStatus = (code: string) => <StatusBadge label={codeText('medicalStatus', code)} tone={MEDICAL_STATUS_TONES[code as MedicalStatus] ?? 'neutral'} />
const outcomeText = (outcome: string | null) => (outcome ? codeText('outcome', outcome) : rt('none'))
const count = (rows: readonly unknown[]) => <span className="hub__muted">{st('total', { count: rows.length })}</span>
const card = (Icon: typeof Activity) => <Icon size={18} aria-hidden="true" />

/**
 * What a summary says, on its own page and in the full preview. Only what the server sent is shown: clinical parts are
 * absent for who may not read them. `sections` narrows it to the ones chosen in the setup.
 */
export function SummaryReport({ content, sections = content.sections as SummarySection[] }: { content: SummaryContent; sections?: readonly SummarySection[] }) {
  const part = <T,>(section: SummarySection, value: T | null | undefined): T | null => (sections.includes(section) ? (value ?? null) : null)
  const personal = part('personal-info', content.personal)
  const fitness = part('fit-to-work', content.fitness)
  const timeline = part('fit-to-work', content.timeline)
  const certificates = part('certificates', content.certificates)
  const nextDue = part('certificates', content.nextDue)
  const insights = part('insights', content.insights)
  const immunizations = part('immunizations', content.immunizations)
  const compliance = part('compliance-notes', content.compliance)
  const examinations = part('examinations', content.examinations)
  const history = part('medical-history', content.history)
  const attachments = part('attachments', content.attachments)
  return (
    <div className="summary-report">
      <EntitySummaryStrip
        label={st('crew')}
        lead={
          <>
            <InitialsAvatar initials={crewInitials(content.crew.name)} size={44} />
            <div className="hub__stack">
              <strong>{content.crew.name}</strong>
              <span className="hub__muted">{st('crewId', { id: content.crew.employeeNumber })}</span>
            </div>
          </>
        }
        items={[
          ...(personal
            ? [
                { id: 'rank', label: st('position'), value: personal.rank },
                { id: 'assignment', label: st('assignment'), value: personal.vessel ?? codeText('assignment', 'none'), secondary: personal.vessel ? codeText('assignment', personal.assignment) : undefined },
              ]
            : []),
          { id: 'asOf', label: st('asOf'), value: dateText(content.asOf) },
        ]}
      />
      {content.restricted.length > 0 ? (
        <InfoCallout tone="info">
          <p>{st('restricted', { sections: content.restricted.map((code) => codeText('actions.summary.sections', code)).join(', ') })}</p>
        </InfoCallout>
      ) : null}
      <div className="summary-report__cards">
        {fitness ? (
          <Panel title={st('readiness')} icon={card(ShieldCheck)}>
            <p className="summary-report__ready">
              <StatusBadge label={readyText(fitness.readiness)} tone={readyTone(fitness.readiness)} /> {medicalStatus(fitness.medicalStatus)}
            </p>
            <p>{codeText('actions.update.complete.reasons', fitness.reason)}</p>
            <p className="hub__muted">{fitness.validUntil ? st('clearanceUntil', { date: dateText(fitness.validUntil) }) : st('noClearance')}</p>
          </Panel>
        ) : null}
        {insights ? (
          <Panel title={st('sections.insights')} icon={card(Lightbulb)}>
            <SummaryInsights insights={insights} />
          </Panel>
        ) : null}
        <Generated content={content} sections={sections} />
        {nextDue ? (
          <Panel title={st('nextDue')} icon={card(CalendarClock)}>
            <KeyValueList
              rows={[
                { id: 'renewal', label: st('medicalRenewal'), value: dueText(nextDue.medicalRenewal) },
                { id: 'vaccine', label: st('nextVaccine'), value: dueText(nextDue.vaccine) },
              ]}
            />
            <h3 className="summary-report__heading">{st('actionRequired')}</h3>
            {nextDue.actions.length === 0 ? (
              <p className="hub__muted">{st('noAction')}</p>
            ) : (
              <StatusChecklist
                label={st('actionRequired')}
                statusText={{ passed: '', failed: '', warning: st('needsAction') }}
                items={nextDue.actions.map((action, index) => ({ id: String(index), label: actionText(action), status: 'warning' }))}
              />
            )}
          </Panel>
        ) : null}
      </div>
      {certificates ? (
        <DataTableCard title={st('certificates')} titleIcon={card(FileBadge)} action={count(certificates)} rows={certificates} columns={certificateColumns()} rowKey={certificateKey(certificates)} empty={st('none.certificates')} />
      ) : null}
      {timeline ? (
        <Panel title={st('timeline')} icon={card(Activity)}>
          <HorizontalWorkflowTracker
            variant="numbered"
            label={st('timeline')}
            stateText={{ completed: st('step.done'), current: st('step.open'), upcoming: st('step.open'), stopped: st('step.open') }}
            steps={timeline.map((step) => ({
              id: step.code,
              label: codeText('actions.summary.steps', step.code),
              state: step.state === 'done' ? 'completed' : 'upcoming',
              detail: step.on ? dateText(step.on) : undefined,
            }))}
          />
        </Panel>
      ) : null}
      {immunizations ? (
        <DataTableCard title={st('sections.immunizations')} titleIcon={card(Syringe)} action={count(immunizations)} rows={immunizations} columns={certificateColumns()} rowKey={certificateKey(immunizations)} empty={st('none.immunizations')} />
      ) : null}
      {examinations ? (
        <DataTableCard title={st('sections.examinations')} titleIcon={card(HeartPulse)} action={count(examinations)} rows={examinations} columns={examColumns()} rowKey={(exam) => exam.recordNumber} empty={st('none.period')} />
      ) : null}
      {history ? (
        <DataTableCard title={st('sections.medical-history')} titleIcon={card(ClipboardList)} action={count(history)} rows={history} columns={historyColumns()} rowKey={(entry) => entry.recordNumber} empty={st('none.period')} />
      ) : null}
      {attachments ? (
        <DataTableCard title={st('sections.attachments')} titleIcon={card(Paperclip)} action={count(attachments)} rows={attachments} columns={attachmentColumns()} rowKey={(file) => attachments.indexOf(file)} empty={st('none.period')} />
      ) : null}
      {compliance ? (
        <KeyValueCard
          title={st('sections.compliance-notes')}
          titleIcon={card(ShieldCheck)}
          rows={[
            { id: 'compliance', label: st('compliance'), value: <StatusBadge label={codeText('compliance', compliance.compliance)} tone={COMPLIANCE_TONES[compliance.compliance as ComplianceResult] ?? 'neutral'} /> },
            { id: 'met', label: st('requirements'), value: st('met', { met: compliance.met, required: compliance.required }) },
            { id: 'next', label: st('nextExpiry'), value: dateText(compliance.nextExpiry) },
            ...(compliance.restrictions ? [{ id: 'restrictions', label: st('restrictions'), value: compliance.restrictions }] : []),
          ]}
        />
      ) : null}
    </div>
  )
}

/** "Medical Summary (Generated)". What the examination says needs clinical access; without it the outcome alone is told. */
function Generated({ content, sections }: { content: SummaryContent; sections: readonly SummarySection[] }) {
  const medical = sections.includes('examinations') ? content.medical : null
  const status = medical?.recommendation ?? (sections.includes('fit-to-work') ? content.fitness?.medicalStatus : null)
  const rows: KeyValueRow[] = [
    { id: 'type', label: st('type'), value: codeText('actions.summary.types', content.type) },
    { id: 'period', label: st('periodCovered'), value: periodText(content) },
  ]
  if (medical) {
    rows.push({ id: 'peme', label: st('peme'), value: medical.peme ? `${outcomeText(medical.peme.outcome)} · ${dateText(medical.peme.examDate)}` : st('noPeme') })
  }
  if (status) rows.push({ id: 'health', label: st('health'), value: medicalStatus(status) })
  if (medical) {
    rows.push(
      { id: 'assessments', label: st('assessments'), value: medical.assessments ? <Assessments assessments={medical.assessments} /> : st('notRecorded') },
      { id: 'restrictions', label: st('restrictions'), value: medical.restrictions ?? st('noRestrictions') },
      { id: 'recommendation', label: st('recommendation'), value: codeText('actions.summary.recommendations', medical.recommendation) },
    )
  }
  return <KeyValueCard title={st('generated')} titleIcon={card(FileText)} rows={rows} />
}

function Assessments({ assessments }: { assessments: readonly SummaryAssessment[] }) {
  if (assessments.length === 0) return <>{st('notRecorded')}</>
  return (
    <ul className="summary-report__assessments">
      {assessments.map((assessment, index) => (
        <li key={index} className={isFlagged(assessment) ? 'summary-report__flagged' : undefined}>
          {assessment.name}: {assessmentText(assessment)}
        </li>
      ))}
    </ul>
  )
}

const lines = (first: ReactNode, second: string | null | undefined) => (
  <div className="hub__stack">
    <span>{first}</span>
    {second ? <span className="hub__muted">{second}</span> : null}
  </div>
)
const heading = (id: string) => st(`columns.${id}`)
/** A type can be there twice, e.g. an expired one beside its renewal. */
const certificateKey = (certificates: readonly SummaryCertificate[]) => (certificate: SummaryCertificate) => certificates.indexOf(certificate)

function certificateColumns(): readonly DataColumn<SummaryCertificate>[] {
  return [
    {
      id: 'certificate',
      header: heading('certificate'),
      primary: true,
      cell: ({ typeName, number, issuer, critical }) => lines(typeName, [number, issuer, critical ? st('critical') : null].filter(Boolean).join(' · ')),
    },
    { id: 'issued', header: heading('issued'), cell: ({ issuedOn }) => dateText(issuedOn) },
    { id: 'expires', header: heading('expires'), cell: ({ expiresOn, issuedOn }) => (expiresOn ? dateText(expiresOn) : issuedOn ? st('noExpiry') : rt('none')) },
    {
      id: 'status',
      header: heading('status'),
      cell: ({ status, hasProblem, toBeConfirmed }) =>
        hasProblem ? (
          <StatusBadge label={st('problem')} tone="danger" />
        ) : toBeConfirmed && status === 'missing' ? (
          <StatusBadge label={st('toBeConfirmed')} tone="neutral" />
        ) : (
          <StatusBadge label={codeText('certificateStatus', status)} tone={CERTIFICATE_TONES[status as CertificateStatus] ?? 'neutral'} />
        ),
    },
  ]
}

function examColumns(): readonly DataColumn<SummaryExam>[] {
  return [
    { id: 'record', header: heading('record'), primary: true, cell: (exam) => lines(exam.recordNumber, purposeText(exam)) },
    { id: 'date', header: heading('date'), cell: (exam) => lines(dateText(exam.examDate), exam.provider) },
    { id: 'outcome', header: heading('outcome'), cell: (exam) => outcomeText(exam.outcome) },
    { id: 'results', header: heading('results'), cell: (exam) => <Assessments assessments={exam.assessments} /> },
  ]
}

function historyColumns(): readonly DataColumn<SummaryHistoryEntry>[] {
  return [
    { id: 'record', header: heading('record'), primary: true, cell: (entry) => lines(entry.recordNumber, purposeText(entry) ?? st('certificatesFiled')) },
    { id: 'date', header: heading('date'), cell: (entry) => lines(dateText(entry.on), entry.provider) },
    { id: 'physician', header: heading('physician'), cell: (entry) => entry.physicianName ?? rt('none') },
    { id: 'outcome', header: heading('outcome'), cell: (entry) => lines(outcomeText(entry.outcome), entry.restrictions) },
  ]
}

function attachmentColumns(): readonly DataColumn<SummaryAttachment>[] {
  return [
    { id: 'document', header: heading('document'), primary: true, cell: (file) => file.documentType },
    { id: 'record', header: heading('record'), cell: (file) => file.recordNumber },
    { id: 'added', header: heading('added'), cell: (file) => dateText(file.addedOn) },
  ]
}
