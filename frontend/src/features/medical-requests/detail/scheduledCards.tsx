import { useState } from 'react'
import { CalendarClock, Download, Eye, FileText, Lock, MapPin, Stethoscope, Upload } from 'lucide-react'
import { DetailPanel } from '../../../components/DetailPanel.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { ContactLinks } from '../../../components/feedback/ContactLinks.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { DocumentTable } from '../../../components/files/DocumentTable.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { KeyValueCard, KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { procedureStatusLabel, procedureStatusTone } from '../statusConfig.ts'
import { isRestrictedDocument, type ClinicScheduleDetails, type ScheduledProcedure, type StageDocument } from '../types/requestDetail.ts'
import { coverageLabel, dt } from './detailText.ts'
import { useDocumentViewer } from './useDocumentViewer.tsx'

// The Clinic Scheduled stage's cards (medical-request-detail.md, sections 10.4 and S7, S8).

type StageDocumentsCardProps = {
  requestId: number
  documents: StageDocument[]
  service: RequestDetailService
  /** The viewer may upload a document now (the frame's `upload-document`). */
  canUpload: boolean
  onUpload: () => void
  /** Replaces "Documents at this Stage", e.g. "Documents (Final Stage)" (F10). */
  title?: string
}

/**
 * Documents at this Stage as a table (S7): View and Download through the audited content endpoint. A clinical or
 * clearance document the viewer may not open (M6, R3) shows only its type, stage and time, with a lock and no buttons:
 * the API sends no id or file name for it. The results' final documents are marked Final (R12).
 */
export function StageDocumentsCard({ requestId, documents, service, canUpload, onUpload, title }: StageDocumentsCardProps) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.stageDocuments.${key}`, options)
  const fileText = (key: string, options?: Record<string, unknown>) => dt(`overview.documents.${key}`, options)
  const viewer = useDocumentViewer(requestId, service)

  return (
    <Panel
      title={title ?? text('title')}
      icon={<FileText size={18} aria-hidden="true" />}
      action={
        canUpload ? (
          <button type="button" className="button button--small print-hidden" onClick={onUpload}>
            <Upload size={14} aria-hidden="true" />
            {dt('actions.upload-document')}
          </button>
        ) : undefined
      }
    >
      {documents.length === 0 ? (
        <p className="request-overview__empty">{text('none')}</p>
      ) : (
        <DocumentTable
          caption={text('listLabel')}
          columns={{
            document: text('columns.document'),
            status: text('columns.status'),
            uploadedOn: text('columns.uploadedOn'),
            action: text('columns.action'),
          }}
          rows={documents.map((document, index) =>
            isRestrictedDocument(document)
              ? {
                  id: `restricted-${index}`,
                  fileName: document.documentType,
                  contentType: '',
                  icon: <Lock size={18} className="document-table__restricted-icon" aria-hidden="true" />,
                  detail: text('restrictedDetail', { stage: text(`stage.${document.stage}`) }),
                  status: <StatusBadge label={text('restricted')} tone="neutral" />,
                  uploadedOn: <time dateTime={document.uploadedAt}>{formatMoment(document.uploadedAt)}</time>,
                  actions: <span className="document-table__note">{text('restrictedNote')}</span>,
                }
              : {
                  id: document.id,
                  fileName: document.fileName,
                  contentType: document.contentType,
                  detail: text('detail', {
                    type: document.documentType,
                    size: formatFileSize(document.sizeBytes),
                    stage: text(`stage.${document.stage}`),
                  }),
                  // Linked to the recorded results (R12).
                  status: document.final ? (
                    <StatusBadge label={text('final')} tone="info" />
                  ) : (
                    <StatusBadge label={text('uploaded')} tone="success" />
                  ),
                  uploadedOn: <time dateTime={document.uploadedAt}>{formatMoment(document.uploadedAt)}</time>,
                  actions: (
                    <>
                      <button
                        type="button"
                        className="button button--small"
                        onClick={() => viewer.view(document)}
                        aria-label={fileText('view', { name: document.fileName })}
                      >
                        <Eye size={14} aria-hidden="true" />
                        {fileText('viewShort')}
                      </button>
                      <button
                        type="button"
                        className="button button--small"
                        onClick={() => void viewer.download(document)}
                        aria-label={fileText('download', { name: document.fileName })}
                      >
                        <Download size={14} aria-hidden="true" />
                        {fileText('downloadShort')}
                      </button>
                    </>
                  ),
                }
          )}
        />
      )}
      {viewer.downloadError ? (
        <p className="request-overview__error" role="alert">
          {viewer.downloadError}
        </p>
      ) : null}
      {viewer.dialog}
    </Panel>
  )
}

/** "10:15 AM (Asia/Manila)": the time is on the clinic's clock. */
function clinicTime(time: string | null, timeZoneId: string | null): string | null {
  if (!time) {
    return null
  }
  return timeZoneId ? dt('overview.schedule.timeInZone', { time: formatTime(time), zone: timeZoneId }) : formatTime(time)
}

/** The clinic's confirmed appointment (section 10.4), with View Clinic Location and Contact Clinic (S8). */
export function ClinicScheduleDetailsCard({ schedule }: { schedule: ClinicScheduleDetails }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.clinicSchedule.${key}`, options)
  const [locationOpen, setLocationOpen] = useState(false)
  const clinic = schedule.clinic
  const address = clinic ? [clinic.address, clinic.city].filter(Boolean).join(', ') : ''
  const hasContact = Boolean(clinic?.phone?.trim() || clinic?.email?.trim())
  const contact = clinic && hasContact ? (
    <ContactLinks
      phone={clinic.phone}
      email={clinic.email}
      callLabel={(phone) => text('call', { clinic: clinic.name, phone })}
      emailLabel={(email) => text('email', { clinic: clinic.name, email })}
    />
  ) : null

  return (
    <>
      <KeyValueCard
        title={text('title')}
        titleIcon={<CalendarClock size={18} aria-hidden="true" />}
        rows={[
          { id: 'clinic', label: text('clinic'), value: clinic?.name },
          { id: 'address', label: text('address'), value: address },
          { id: 'date', label: text('date'), value: schedule.appointmentDate ? formatDate(schedule.appointmentDate) : null },
          { id: 'time', label: text('time'), value: clinicTime(schedule.appointmentStartTime, schedule.timeZoneId) },
          { id: 'purpose', label: text('purpose'), value: schedule.purpose },
          { id: 'coverage', label: text('coverage'), value: schedule.coverage ? coverageLabel(schedule.coverage) : null },
          { id: 'reference', label: text('reference'), value: schedule.referenceNumber },
          {
            id: 'status',
            label: text('status'),
            value: (
              <span className="clinic-schedule-card__status">
                <StatusBadge label={text('confirmed')} tone="success" />
                {schedule.rescheduleCount > 0 ? <span>{text('rescheduled', { count: schedule.rescheduleCount })}</span> : null}
              </span>
            ),
          },
          { id: 'confirmed-on', label: text('confirmedOn'), value: schedule.confirmedAt ? <time dateTime={schedule.confirmedAt}>{formatMoment(schedule.confirmedAt)}</time> : null },
          { id: 'confirmed-by', label: text('confirmedBy'), value: schedule.confirmedBy },
          // Only once checked in (M3); the Scheduled layout is unchanged.
          ...(schedule.checkedInAt
            ? [
                { id: 'checked-in-on', label: text('checkedInAt'), value: <time dateTime={schedule.checkedInAt}>{formatMoment(schedule.checkedInAt)}</time> },
                { id: 'checked-in-by', label: text('checkedInBy'), value: schedule.checkedInBy ?? null },
              ]
            : []),
        ]}
        footer={
          clinic ? (
            <div className="clinic-schedule-card__footer">
              <div className="clinic-schedule-card__contact">
                <p className="clinic-schedule-card__label">{text('contact')}</p>
                {contact ?? <p className="request-overview__empty">{text('noContact')}</p>}
              </div>
              <button type="button" className="button button--small print-hidden" onClick={() => setLocationOpen(true)}>
                <MapPin size={14} aria-hidden="true" />
                {text('viewLocation')}
              </button>
            </div>
          ) : undefined
        }
      />
      {locationOpen && clinic ? (
        <DetailPanel
          title={clinic.name}
          subtitle={clinic.city ?? undefined}
          onClose={() => setLocationOpen(false)}
          closeLabel={text('location.close')}
          // The Overview has no side column to hold it, so it is always a drawer over the page.
          drawerQuery="(min-width: 0px)"
        >
          <KeyValueList
            rows={[
              { id: 'address', label: text('location.address'), value: address },
              { id: 'time-zone', label: text('location.timeZone'), value: schedule.timeZoneId },
              { id: 'contact', label: text('location.contact'), value: contact },
            ]}
          />
          <p className="request-overview__empty clinic-schedule-card__note">{text('location.note')}</p>
        </DetailPanel>
      ) : null}
    </>
  )
}

/** The request's procedures (S4): conditional ones marked "(if required)"; none without a package. */
export function ScheduledProceduresCard({ procedures }: { procedures: ScheduledProcedure[] }) {
  const text = (key: string) => dt(`overview.procedures.${key}`)
  return (
    <Panel title={text('title')} icon={<Stethoscope size={18} aria-hidden="true" />}>
      {procedures.length === 0 ? (
        <p className="request-overview__empty">{text('none')}</p>
      ) : (
        <ul className="procedure-list" aria-label={text('listLabel')}>
          {procedures.map((procedure) => (
            <li key={procedure.id} className="procedure-list__item">
              <span className="procedure-list__name">
                {procedure.name}
                {procedure.conditional ? <span className="procedure-list__conditional"> {text('conditional')}</span> : null}
              </span>
              <StatusBadge label={procedureStatusLabel(procedure.status)} tone={procedureStatusTone(procedure.status)} />
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
