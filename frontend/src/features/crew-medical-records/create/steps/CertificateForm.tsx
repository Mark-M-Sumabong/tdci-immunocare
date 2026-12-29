import { Eye, Trash2 } from 'lucide-react'
import { useEffect, useState } from 'react'
import { FileDropZone } from '../../../../components/files/FileDropZone.tsx'
import { FileList, FileRow } from '../../../../components/files/FileList.tsx'
import { FilePreviewDialog } from '../../../../components/files/FilePreviewDialog.tsx'
import { formatFileSize } from '../../../../components/files/fileSize.ts'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { saveBlob } from '../../../../utils/saveBlob.ts'
import { checkFile } from '../../../medical-requests/create/steps/ReviewAttachStep/reviewAttachSchema.ts'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { codeText, ht } from '../../hub/recordsText.ts'
import { CERTIFICATE_LIMITS, checkCertificate, EMPTY_CERTIFICATE, expiryRule, hasErrors, type CertificateValues } from '../recordForm.ts'
import type { OpenCertificate, StepProps } from '../StepProps.ts'
import type { WizardCertificateType } from '../types.ts'
import { ct, fileErrorText } from '../wizardText.ts'

export const ACCEPTED_FILES = '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png'

type CertificateFormProps = StepProps & {
  form: OpenCertificate
  onForm: (form: OpenCertificate) => void
  /** The types of the chosen category. */
  types: readonly WizardCertificateType[]
}

/** One certificate, typed in by hand. It is saved, with its file, as soon as the form is sent. */
export function CertificateForm({ wizard, values: record, options, services, today, form, onForm, types }: CertificateFormProps) {
  const { editing, values } = form
  const [errors, setErrors] = useState<FieldErrors>({})
  const type = options.certificateTypes.find((item) => item.code === values.typeCode)
  const expiry = expiryRule(type, values.issuedOn, record.purpose, options)
  // The type being changed or replaced stays a choice in every category.
  const choices = type && !types.includes(type) ? [type, ...types] : types

  const set = <K extends keyof CertificateValues>(key: K, value: CertificateValues[K]) => {
    onForm({ ...form, values: { ...values, [key]: value } })
    setErrors((current) => (current[key] ? { ...current, [key]: undefined } : current))
  }
  const take = ([file]: File[]) => {
    const refused = checkFile(file)
    if (refused) setErrors((current) => ({ ...current, file: [fileErrorText(refused)] }))
    else set('file', file)
  }

  const submit = async () => {
    const wrong = checkCertificate(values, type, expiry.usual, today)
    setErrors(wrong)
    if (hasErrors(wrong)) return
    // Only what this type has: a value left from another type would be refused.
    const input = { ...values, outcome: type?.needsOutcome ? values.outcome : '' }
    try {
      await wizard.change((draft) =>
        editing ? services.certificates.change(draft.id, editing.id, editing.version, input) : services.certificates.add(draft.id, input),
      )
      onForm({ editing: null, values: EMPTY_CERTIFICATE })
    } catch (error) {
      const fields = error instanceof ApiProblem ? error.fieldErrors : {}
      const known = Object.keys(fields).some((field) => field in EMPTY_CERTIFICATE && field !== 'file')
      setErrors(known ? fields : { file: [fileErrorText(error)] })
    }
  }

  const attached = values.file ?? null
  return (
    <form
      className="record-wizard__certificate"
      aria-label={ct(editing ? 'certificates.edit' : 'certificates.add')}
      noValidate
      onSubmit={(event) => {
        event.preventDefault()
        void submit()
      }}
    >
      {/* TODO(ocr): auto-fill the form from the file, once a service for it is approved. */}
      <FileDropZone
        prompt={ct('files.promptOne')}
        browseLabel={ct('files.browse')}
        hint={ct('files.hint')}
        accept={ACCEPTED_FILES}
        multiple={false}
        disabled={wizard.busy !== null}
        error={errors.file?.[0]}
        onFiles={take}
      />
      {attached ? (
        <FileList label={ct('files.chosen')}>
          <ChosenFile file={attached} onRemove={() => set('file', null)} />
        </FileList>
      ) : editing?.fileName && !values.removeFile ? (
        <FileList label={ct('files.chosen')}>
          <FileRow
            fileName={editing.fileName}
            contentType=""
            meta={ct('files.stored')}
            actions={
              <button type="button" className="button button--small" onClick={() => set('removeFile', true)}>
                <Trash2 size={14} aria-hidden="true" />
                {ct('files.remove')}
              </button>
            }
          />
        </FileList>
      ) : null}
      <h3 className="record-wizard__heading">{ct(editing ? 'certificates.edit' : 'certificates.add')}</h3>
      {values.replacesCertificateId !== null ? <p className="field__hint">{ct('certificates.replacing', { type: type?.name ?? '' })}</p> : null}
      <div className="record-wizard__fields">
        <SelectField
          id="typeCode"
          label={ct('certificates.type')}
          placeholder={ct('certificates.chooseType')}
          required
          requiredText={ct('required')}
          // A replacement is of the same type.
          disabled={values.replacesCertificateId !== null}
          options={choices.map((item) => ({ value: item.code, label: item.name }))}
          value={values.typeCode}
          onChange={(code) => set('typeCode', code)}
          error={errors.typeCode?.[0] ?? errors.replacesCertificateId?.[0]}
        />
        <TextField
          id="issuer"
          label={ct('certificates.issuer')}
          required
          requiredText={ct('required')}
          maxLength={CERTIFICATE_LIMITS.issuer}
          value={values.issuer}
          onChange={(typed) => set('issuer', typed)}
          error={errors.issuer?.[0]}
        />
        <TextField
          id="number"
          label={ct('certificates.number')}
          maxLength={CERTIFICATE_LIMITS.number}
          value={values.number}
          onChange={(typed) => set('number', typed)}
          error={errors.number?.[0]}
        />
        <TextField
          id="issuedOn"
          type="date"
          label={ct('certificates.issuedOn')}
          required
          requiredText={ct('required')}
          max={today}
          value={values.issuedOn}
          onChange={(date) => set('issuedOn', date)}
          error={errors.issuedOn?.[0]}
        />
        <TextField
          id="expiresOn"
          type="date"
          label={ct('certificates.expiresOn')}
          min={values.issuedOn || undefined}
          value={values.expiresOn}
          onChange={(date) => set('expiresOn', date)}
          hint={
            values.expiresOn
              ? expiry.latest && values.expiresOn > expiry.latest
                ? ct('certificates.tooLong', { date: formatDate(expiry.latest) })
                : undefined
              : type?.needsExpiry && expiry.usual
                ? ct('certificates.usualExpiry', { date: formatDate(expiry.usual) })
                : type && !type.needsExpiry
                  ? ct('certificates.optionalExpiry')
                  : undefined
          }
          error={errors.expiresOn?.[0]}
        />
        {type?.needsOutcome ? (
          <SelectField
            id="certificateOutcome"
            label={ct('certificates.outcome')}
            placeholder={ct('certificates.chooseOutcome')}
            required
            requiredText={ct('required')}
            options={['Acceptable', 'NotAcceptable'].map((code) => ({ value: code, label: codeText('certificateOutcome', code) }))}
            value={values.outcome}
            onChange={(outcome) => set('outcome', outcome)}
            error={errors.outcome?.[0]}
          />
        ) : null}
      </div>
      <div className="record-wizard__buttons">
        <button
          type="button"
          className="button"
          disabled={wizard.busy !== null}
          onClick={() => {
            setErrors({})
            onForm({ editing: null, values: EMPTY_CERTIFICATE })
          }}
        >
          {ct(editing || values.replacesCertificateId !== null ? 'certificates.cancel' : 'certificates.clear')}
        </button>
        <button type="submit" className="button button--primary" disabled={wizard.busy !== null}>
          {ct(editing ? 'certificates.save' : 'certificates.submit')}
        </button>
      </div>
    </form>
  )
}

/** A file chosen here and not sent yet: it can still be looked at, straight from this computer. */
export function ChosenFile({ file, onRemove }: { file: File; onRemove: () => void }) {
  const [url, setUrl] = useState<string | null>(null)
  useEffect(
    () => () => {
      if (url) URL.revokeObjectURL(url)
    },
    [url],
  )
  return (
    <>
      <FileRow
        fileName={file.name}
        contentType={file.type}
        meta={formatFileSize(file.size)}
        actions={
          <>
            <button type="button" className="button button--small" onClick={() => setUrl(URL.createObjectURL(file))}>
              <Eye size={14} aria-hidden="true" />
              {ct('files.view')}
              <span className="visually-hidden"> {file.name}</span>
            </button>
            <button type="button" className="button button--small" onClick={onRemove}>
              <Trash2 size={14} aria-hidden="true" />
              {ct('files.remove')}
              <span className="visually-hidden"> {file.name}</span>
            </button>
          </>
        }
      />
      {url ? (
        <FilePreviewDialog
          title={file.name}
          contentType={file.type}
          state={{ kind: 'ready', url }}
          texts={{
            loading: ht('file.loading'),
            failed: ht('file.failed'),
            frameTitle: ht('file.frame', { name: file.name }),
            imageAlt: ht('file.frame', { name: file.name }),
            unsupported: ht('file.unsupported'),
            download: ht('file.download'),
            close: ht('file.close'),
          }}
          onDownload={() => saveBlob(file, file.name)}
          onClose={() => setUrl(null)}
        />
      ) : null}
    </>
  )
}
