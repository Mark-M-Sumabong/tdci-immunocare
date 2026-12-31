import { Eye, RefreshCw, Trash2 } from 'lucide-react'
import { useRef, useState } from 'react'
import { DataTable } from '../../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { FileDropZone } from '../../../../components/files/FileDropZone.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { StatusChecklist } from '../../../../components/StatusChecklist.tsx'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { checkFile } from '../../../medical-requests/create/steps/ReviewAttachStep/reviewAttachSchema.ts'
import { ImpactChecklist } from '../../../medical-requests/detail/actions/ImpactChecklist.tsx'
import { ACCEPTED_FILES } from '../../create/steps/CertificateForm.tsx'
import type { WizardOptions } from '../../create/types.ts'
import { ct, fileErrorText } from '../../create/wizardText.ts'
import type { RecordUpdatesService } from '../../services/recordUpdates.ts'
import type { RecordUpdate, UpdateDocument } from './types.ts'
import { UpdateChecks } from './UpdateChecks.tsx'
import { insights, isExam, uploadedCount, upt } from './updateForm.ts'

const OWN_FILE = 'certificate'

type AttachDocumentsStepProps = {
  update: RecordUpdate
  options: WizardOptions
  service: RecordUpdatesService
  busy: boolean
  /** Runs a change that answers the update; throws what went wrong with it. */
  onWork: (work: (current: RecordUpdate) => Promise<RecordUpdate>) => Promise<void>
  onView: (document: UpdateDocument) => void
}

export function AttachDocumentsStep({ update, options, service, busy, onWork, onView }: AttachDocumentsStepProps) {
  const ownFile = !isExam(update) && update.type !== 'end-use'
  const [type, setType] = useState(ownFile ? OWN_FILE : '')
  const [typeMissing, setTypeMissing] = useState(false)
  const [failed, setFailed] = useState<{ name: string; text: string }[]>([])
  const picker = useRef<HTMLInputElement>(null)
  const replacing = useRef<UpdateDocument | null>(null)
  const required = update.requirements.length

  const run = async (name: string, work: (current: RecordUpdate) => Promise<RecordUpdate>) => {
    try {
      await onWork(work)
    } catch (error) {
      setFailed((current) => [...current, { name, text: fileErrorText(error) }])
    }
  }

  // One after another: each upload needs the draft as the last one left it. A certificate has one file: the last one stays.
  const upload = async (files: File[]) => {
    if (!type) {
      setTypeMissing(true)
      return
    }
    setFailed([])
    for (const file of files) {
      const refused = checkFile(file)
      if (refused) setFailed((current) => [...current, { name: file.name, text: fileErrorText(refused) }])
      else await run(file.name, (current) => service.addDocument(current.id, file, type === OWN_FILE ? null : Number(type)))
    }
  }

  const replace = async (file: File | undefined) => {
    const old = replacing.current
    replacing.current = null
    if (!file || !old) return
    setFailed([])
    const refused = checkFile(file)
    if (refused) {
      setFailed([{ name: file.name, text: fileErrorText(refused) }])
      return
    }
    await run(file.name, async (current) => {
      const added = await service.addDocument(current.id, file, old.ofCertificate ? null : old.documentTypeId)
      // The certificate's own file takes the earlier one's place by itself.
      return old.ofCertificate ? added : service.removeDocument(current.id, old.id)
    })
  }

  return (
    <StepSection title={upt('steps.documents')} description={upt('documents.description')}>
      <section className="record-update__documents">
        <h3 className="record-wizard__heading">{upt('documents.requirements')}</h3>
        {required === 0 ? (
          <p>{upt('documents.noRequirements')}</p>
        ) : (
          <>
            <StatusChecklist
              label={upt('documents.requirements')}
              statusText={{ passed: upt('documents.uploaded'), failed: upt('documents.missing'), pending: upt('documents.missing') }}
              items={update.requirements.map((item) => ({ id: item.code, label: upt(`documents.requirement.${item.code}`), status: item.uploaded ? 'passed' : 'pending' }))}
            />
            <p role="status">{upt('documents.progress', { uploaded: uploadedCount(update), required })}</p>
          </>
        )}
      </section>
      <SelectField
        id="documentTypeId"
        label={upt('documents.type')}
        placeholder={ownFile ? undefined : upt('documents.chooseType')}
        disabled={busy}
        options={[...(ownFile ? [{ value: OWN_FILE, label: upt('documents.certificateFile') }] : []), ...options.documentTypes.map((item) => ({ value: String(item.id), label: item.name }))]}
        value={type}
        onChange={(value) => {
          setType(value)
          setTypeMissing(false)
        }}
        error={typeMissing ? ct('errors.documentType') : undefined}
      />
      <FileDropZone
        prompt={ct(type === OWN_FILE ? 'files.promptOne' : 'files.prompt')}
        browseLabel={ct('files.browse')}
        hint={ct('attachments.hint', { count: update.documents.length, max: options.maxFiles })}
        accept={ACCEPTED_FILES}
        multiple={type !== OWN_FILE}
        disabled={busy || update.documents.length >= options.maxFiles}
        error={update.documents.length >= options.maxFiles ? ct('files.tooMany') : undefined}
        onFiles={(files) => void upload(files)}
      />
      {failed.length > 0 ? (
        <InfoCallout tone="danger">
          {failed.map((item, index) => (
            <p key={index} role="alert">
              {item.name}: {item.text}
            </p>
          ))}
        </InfoCallout>
      ) : null}
      <input
        ref={picker}
        type="file"
        hidden
        accept={ACCEPTED_FILES}
        onChange={(event) => {
          const file = event.target.files?.[0]
          event.target.value = ''
          void replace(file)
        }}
      />
      <DataTable
        rows={update.documents}
        rowKey={(item) => item.id}
        caption={upt('documents.table')}
        busy={busy}
        empty={<p>{upt('documents.none')}</p>}
        columns={[
          { id: 'type', header: upt('documents.columns.type'), primary: true, cell: (item) => (item.ofCertificate ? upt('documents.certificateFile') : item.documentType) },
          { id: 'file', header: upt('documents.columns.file'), cell: (item) => item.fileName },
          { id: 'status', header: upt('documents.columns.status'), cell: () => <StatusBadge label={upt('documents.status.uploaded')} tone="info" /> },
          {
            id: 'action',
            header: upt('documents.columns.action'),
            cell: (item) => (
              <div className="record-wizard__buttons">
                <button type="button" className="button button--small" disabled={busy} onClick={() => onView(item)}>
                  <Eye size={14} aria-hidden="true" />
                  {upt('documents.view')}
                  <span className="visually-hidden"> {item.fileName}</span>
                </button>
                <button
                  type="button"
                  className="button button--small"
                  disabled={busy}
                  onClick={() => {
                    replacing.current = item
                    picker.current?.click()
                  }}
                >
                  <RefreshCw size={14} aria-hidden="true" />
                  {upt('documents.replace')}
                  <span className="visually-hidden"> {item.fileName}</span>
                </button>
                <button type="button" className="button button--small" disabled={busy} onClick={() => void run(item.fileName, (current) => service.removeDocument(current.id, item.id))}>
                  <Trash2 size={14} aria-hidden="true" />
                  {upt('documents.remove')}
                  <span className="visually-hidden"> {item.fileName}</span>
                </button>
              </div>
            ),
          },
        ]}
      />
      <InfoCallout tone="info">
        <p>{upt(update.needsApproval === false ? 'documents.directNote' : 'documents.note')}</p>
      </InfoCallout>
      <div className="record-update__columns">
        <ImpactChecklist
          title={upt('documents.insights')}
          checks={insights(update)}
          describe={(check) => upt(`documents.insight.${check.key}`, check.params)}
        />
        <UpdateChecks update={update} options={options} withDocuments />
      </div>
    </StepSection>
  )
}
