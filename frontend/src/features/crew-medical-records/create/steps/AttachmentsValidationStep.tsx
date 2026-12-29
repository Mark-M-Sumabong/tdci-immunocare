import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { FileDropZone } from '../../../../components/files/FileDropZone.tsx'
import { FileList, FileRow, type FileRowStatus } from '../../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../../components/files/fileSize.ts'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { checkFile } from '../../../medical-requests/create/steps/ReviewAttachStep/reviewAttachSchema.ts'
import { ImpactChecklist } from '../../../medical-requests/detail/actions/ImpactChecklist.tsx'
import { codeText, rt } from '../../hub/recordsText.ts'
import type { KeptValidation, StepProps } from '../StepProps.ts'
import type { WizardOptions } from '../types.ts'
import { checkLines, checkText, coverageName, ct, fileErrorText } from '../wizardText.ts'
import { ACCEPTED_FILES } from './CertificateForm.tsx'

/** A file on its way, or one that was refused. */
type Pending = { key: number; name: string; type: string; status: FileRowStatus }

export function AttachmentsValidationStep({ wizard, draft, values, options, services, validation }: StepProps & { validation: KeptValidation }) {
  const [documentTypeId, setDocumentTypeId] = useState('')
  const [coverage, setCoverage] = useState('')
  const [typeMissing, setTypeMissing] = useState(false)
  const [pending, setPending] = useState<Pending[]>([])
  const chosen = options.documentTypes.find((type) => String(type.id) === documentTypeId)
  const files = draft.attachments.length + draft.certificates.filter((certificate) => certificate.file).length

  const mark = (key: number, text: string) =>
    setPending((current) => current.map((item) => (item.key === key ? { ...item, status: { kind: 'error', text } } : item)))

  // One after another: each upload needs the draft as the last one left it.
  const upload = async (added: File[]) => {
    if (!chosen) {
      setTypeMissing(true)
      return
    }
    const batch = added.map((file, index) => ({
      file,
      row: { key: Date.now() + index, name: file.name, type: file.type, status: { kind: 'uploading', text: ct('files.uploading') } } satisfies Pending,
    }))
    setPending((current) => [...current.filter((item) => item.status.kind === 'uploading'), ...batch.map((item) => item.row)])
    for (const { file, row } of batch) {
      const refused = checkFile(file)
      if (refused) {
        mark(row.key, fileErrorText(refused))
        continue
      }
      try {
        await wizard.change((current) => services.drafts.addAttachment(current.id, file, chosen.id, coverage || null))
        setPending((current) => current.filter((item) => item.key !== row.key))
      } catch (error) {
        mark(row.key, fileErrorText(error))
      }
    }
  }
  const uploading = pending.some((item) => item.status.kind === 'uploading')

  return (
    <StepSection title={ct('steps.attachments')} description={ct('attachments.description')}>
      <div className="record-wizard__fields">
        <SelectField
          id="documentTypeId"
          label={ct('attachments.type')}
          placeholder={ct('attachments.chooseType')}
          options={options.documentTypes.map((type) => ({ value: String(type.id), label: type.name }))}
          value={documentTypeId}
          onChange={(id) => {
            setDocumentTypeId(id)
            setTypeMissing(false)
          }}
          hint={chosen ? ct('attachments.sensitivity', { level: codeText('create.sensitivity', chosen.sensitivity) }) : undefined}
          error={typeMissing ? ct('errors.documentType') : undefined}
        />
        {values.coverage.length > 0 && draft.mode !== 'certificates' ? (
          <SelectField
            id="attachmentCoverage"
            label={ct('attachments.coverage')}
            placeholder={ct('attachments.byType')}
            options={values.coverage.map((code) => ({ value: code, label: coverageName(code, values.coverageOtherText) }))}
            value={coverage}
            onChange={setCoverage}
          />
        ) : null}
      </div>
      <FileDropZone
        prompt={ct('files.prompt')}
        browseLabel={ct('files.browse')}
        hint={ct('attachments.hint', { count: files, max: options.maxFiles })}
        accept={ACCEPTED_FILES}
        disabled={wizard.busy !== null || uploading || files >= options.maxFiles}
        error={files >= options.maxFiles ? ct('files.tooMany') : undefined}
        onFiles={(added) => void upload(added)}
      />
      {draft.attachments.length + pending.length > 0 ? (
        <FileList label={ct('attachments.list')}>
          {draft.attachments.map((file) => (
            <FileRow
              key={file.id}
              fileName={file.fileName}
              contentType={file.contentType}
              meta={[file.documentType, file.coverage ? coverageName(file.coverage, values.coverageOtherText) : null, formatFileSize(file.sizeBytes)].filter(Boolean).join(' · ')}
              control={<StatusBadge label={codeText('create.sensitivity', file.sensitivity)} tone={file.sensitivity === 'Standard' ? 'neutral' : 'info'} prefix={ct('attachments.sensitivityPrefix')} />}
              actions={
                <button
                  type="button"
                  className="button button--small"
                  disabled={wizard.busy !== null || uploading}
                  onClick={() =>
                    wizard
                      .change((current) => services.drafts.removeAttachment(current.id, file.id))
                      .catch((error: unknown) =>
                        setPending((current) => [...current, { key: Date.now(), name: file.fileName, type: file.contentType, status: { kind: 'error', text: fileErrorText(error) } }]),
                      )
                  }
                >
                  <Trash2 size={14} aria-hidden="true" />
                  {ct('files.remove')}
                  <span className="visually-hidden"> {file.fileName}</span>
                </button>
              }
            />
          ))}
          {pending.map((item) => (
            <FileRow key={item.key} fileName={item.name} contentType={item.type} status={item.status} />
          ))}
        </FileList>
      ) : null}
      {values.coverage.includes('HospitalizationIncident') ? (
        <label className="record-wizard__check">
          <input
            type="checkbox"
            checked={values.noIncidents}
            disabled={wizard.busy !== null || uploading}
            // Saved at once, so the checks below follow it.
            onChange={(event) => {
              wizard.setValue('noIncidents', event.target.checked)
              void wizard.save('attachments', true, { noIncidents: event.target.checked })
            }}
          />
          {ct('attachments.noIncidents')}
        </label>
      ) : null}
      <ValidationPanel validation={validation} options={options} />
    </StepSection>
  )
}

/** The server's checks. They compare what was entered with ImmunoCare's own data; they can't tell whether a paper is genuine. */
export function ValidationPanel({ validation, options }: { validation: KeptValidation; options: WizardOptions }) {
  return (
    <div className="record-wizard__validation">
      <ImpactChecklist
        title={ct('check.title')}
        checks={validation.value ? checkLines(validation.value.checks) : null}
        checking={validation.busy}
        error={validation.error}
        describe={(check) => checkText(check, options.certificateTypes)}
        empty=""
      />
      {validation.error ? (
        <button type="button" className="button button--small" onClick={validation.retry}>
          {rt('retry')}
        </button>
      ) : null}
      <InfoCallout tone="info">
        <p>{ct('check.limits')}</p>
      </InfoCallout>
    </div>
  )
}
