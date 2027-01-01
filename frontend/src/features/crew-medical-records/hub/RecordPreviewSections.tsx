import { FileText } from 'lucide-react'
import type { ReactNode } from 'react'
import { RestrictedPlaceholder } from '../../../components/feedback/RestrictedPlaceholder.tsx'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { appPaths } from '../../../routes/appRoute.ts'
import { formatDate } from '../../../utils/format.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import type { CertificateLine, ClinicalTab, RecordExamination, RecordFile, RecordHistoryItem, RecordPreview } from '../types.ts'
import { CERTIFICATE_TONES, codeText, ht, purposeText, rt } from './recordsText.ts'
import type { ViewableFile } from './useRecordFileViewer.tsx'

const OUTCOME_TONES: Record<string, StatusTone> = { FitToWork: 'success', FitWithRestrictions: 'warning', Unfit: 'danger' }

/** Also the printed summary's; without `onView` there is no file button. */
export function CertificatesList({ certificates, onView }: { certificates: readonly CertificateLine[]; onView?: (file: ViewableFile) => void }) {
  if (certificates.length === 0) {
    return <p className="hub__note">{ht('preview.noCertificates')}</p>
  }
  return (
    <table className="records__certificates">
      <thead>
        <tr>
          {['certificate', 'status', 'issued', 'expires'].map((id) => (
            <th key={id} scope="col">
              {ht(`preview.${id}`)}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {certificates.map((line, index) => {
          const { clinical } = line
          const details = [
            line.toBeConfirmed ? ht('preview.toBeConfirmed') : line.required ? null : ht('preview.optional'),
            clinical?.number ? ht('preview.number', { number: clinical.number }) : null,
            clinical?.issuer ? ht('preview.issuer', { name: clinical.issuer }) : null,
            clinical?.outcome ? ht('preview.problem', { outcome: codeText('certificateOutcome', clinical.outcome) }) : null,
          ].filter(Boolean)
          return (
            <tr key={clinical?.id ?? `${line.typeCode}-${index}`}>
              <th scope="row">
                {line.typeName}
                {details.length > 0 ? <span className="hub__muted records__line">{details.join(' · ')}</span> : null}
                {onView && clinical?.hasFile ? (
                  <button
                    type="button"
                    className="records__link"
                    aria-label={ht('preview.viewFileOf', { name: line.typeName })}
                    onClick={() => onView({ source: 'Certificate', id: clinical.id, name: ht('file.certificate', { name: line.typeName }) })}
                  >
                    {ht('preview.viewFile')}
                  </button>
                ) : null}
              </th>
              <td>
                <StatusBadge label={codeText('certificateStatus', line.status)} tone={CERTIFICATE_TONES[line.status] ?? 'neutral'} />
              </td>
              <td>{line.issuedOn ? formatDate(line.issuedOn) : rt('none')}</td>
              <td>{line.expiresOn ? formatDate(line.expiresOn) : line.issuedOn ? ht('preview.noExpiry') : rt('none')}</td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}

/** A clinical tab: the placeholder without clinical access, a sentence when it is empty. */
function Clinical<Item>({ tab, none, children }: { tab: ClinicalTab<Item>; none: string; children: (items: readonly Item[]) => ReactNode }) {
  if (tab.restricted) {
    return <RestrictedPlaceholder title={ht('preview.restricted.title')} text={ht('preview.restricted.text')} />
  }
  return tab.items && tab.items.length > 0 ? children(tab.items) : <p className="hub__note">{none}</p>
}

function Facts({ facts }: { facts: readonly (readonly [string, string | null])[] }) {
  const known = facts.filter((fact): fact is readonly [string, string] => Boolean(fact[1]))
  return known.length === 0 ? null : (
    <dl className="hub__preview-facts">
      {known.map(([id, value]) => (
        <div key={id} className="records__fact">
          <dt>{ht(`preview.${id}`)}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  )
}

function Outcome({ outcome }: { outcome: string | null }) {
  return outcome ? <StatusBadge label={codeText('outcome', outcome)} tone={OUTCOME_TONES[outcome] ?? 'neutral'} /> : null
}

export function HistoryList({ tab }: { tab: ClinicalTab<RecordHistoryItem> }) {
  return (
    <Clinical tab={tab} none={ht('preview.noHistory')}>
      {(items) => (
        <ol className="records__entries">
          {items.map((item) => (
            <li key={item.entryId} className="records__entry">
              <div className="records__entry-head">
                <span className="hub__strong">{item.kind === 'CertificateFiling' ? ht('preview.filing') : purposeText(item)}</span>
                <Outcome outcome={item.outcome} />
              </div>
              <span className="hub__muted">
                {[
                  item.recordNumber,
                  item.examDate ? ht('preview.examined', { date: formatDate(item.examDate) }) : ht('preview.recorded', { date: formatMoment(item.createdAt) }),
                  item.supersededBy ? ht('preview.superseded', { number: item.supersededBy }) : null,
                ]
                  .filter(Boolean)
                  .join(' · ')}
              </span>
              <Facts
                facts={[
                  ['provider', item.provider],
                  ['physician', [item.physicianName, item.physicianLicense].filter(Boolean).join(' · ') || null],
                  ['restrictions', item.restrictionSummary],
                  ['notes', item.notes],
                  ['reviewNotes', item.reviewNotes],
                ]}
              />
            </li>
          ))}
        </ol>
      )}
    </Clinical>
  )
}

/** `requestLinks` when the viewer can open medical requests; never on paper. */
export function ExaminationsList({ tab, requestLinks = false }: { tab: ClinicalTab<RecordExamination>; requestLinks?: boolean }) {
  return (
    <Clinical tab={tab} none={ht('preview.noExaminations')}>
      {(items) => (
        <ol className="records__entries">
          {items.map((exam) => (
            <li key={exam.entryId} className="records__entry">
              <div className="records__entry-head">
                <span className="hub__strong">{purposeText(exam)}</span>
                <Outcome outcome={exam.outcome} />
              </div>
              <span className="hub__muted">{[exam.recordNumber, ht('preview.examined', { date: formatDate(exam.examDate) }), exam.provider].filter(Boolean).join(' · ')}</span>
              {exam.tests.length > 0 ? (
                <ul className="records__tests" aria-label={ht('preview.tests')}>
                  {exam.tests.map((test, index) => (
                    <li key={index}>
                      <span>{test.name}</span>
                      <span className="hub__muted">
                        {[test.resultName, test.result ? codeText('testResult', test.result) : null].filter(Boolean).join(' · ') || codeText('testStatus', test.status)}
                      </span>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="hub__muted hub__note">{ht('preview.noTests')}</p>
              )}
              {requestLinks && exam.medicalRequestId !== null ? (
                <a href={appPaths.request(exam.medicalRequestId)} onClick={(event) => followLink(event, appPaths.request(exam.medicalRequestId!))}>
                  {ht('preview.openRequest')}
                </a>
              ) : null}
            </li>
          ))}
        </ol>
      )}
    </Clinical>
  )
}

export function AttachmentsList({ tab, onView }: { tab: ClinicalTab<RecordFile>; onView: (file: ViewableFile) => void }) {
  return (
    <Clinical tab={tab} none={ht('preview.noFiles')}>
      {(files) => (
        <ul className="records__entries">
          {files.map((file) => (
            <li key={`${file.source}-${file.id}`} className="records__entry">
              <div className="records__entry-head">
                <span className="records__file">
                  <FileText size={16} aria-hidden="true" />
                  <span className="hub__strong">{file.fileName}</span>
                </span>
                <button
                  type="button"
                  className="button button--small"
                  aria-label={ht('preview.viewFileOf', { name: file.fileName })}
                  onClick={() => onView({ source: file.source, id: file.id, name: file.fileName })}
                >
                  {ht('preview.viewFile')}
                </button>
              </div>
              <span className="hub__muted">
                {[
                  file.documentTypeName,
                  file.coverage ? codeText('coverage', file.coverage) : null,
                  file.recordNumber,
                  formatFileSize(file.sizeBytes),
                  ht('preview.uploaded', { date: formatMoment(file.uploadedAt) }),
                ]
                  .filter(Boolean)
                  .join(' · ')}
              </span>
            </li>
          ))}
        </ul>
      )}
    </Clinical>
  )
}

/** The answer holds only the asked tab. */
export function RecordSection({ preview, requestLinks, onView }: { preview: RecordPreview; requestLinks: boolean; onView: (file: ViewableFile) => void }) {
  if (preview.certificates) return <CertificatesList certificates={preview.certificates} onView={onView} />
  if (preview.history) return <HistoryList tab={preview.history} />
  if (preview.examinations) return <ExaminationsList tab={preview.examinations} requestLinks={requestLinks} />
  return preview.attachments ? <AttachmentsList tab={preview.attachments} onView={onView} /> : null
}
