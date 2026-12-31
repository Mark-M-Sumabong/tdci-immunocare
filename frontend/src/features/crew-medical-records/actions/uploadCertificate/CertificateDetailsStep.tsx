import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import type { CertificateValues } from '../../create/recordForm.ts'
import { CertificateFields } from '../../create/steps/CertificateFields.tsx'
import type { WizardOptions } from '../../create/types.ts'
import { ct } from '../../create/wizardText.ts'
import { ht } from '../../hub/recordsText.ts'
import { UploadedFile, type PickedFile, type StoredFile } from './SelectFileStep.tsx'
import { changeCertificate, ut } from './uploadForm.ts'

type CertificateDetailsStepProps = {
  picked: PickedFile | null
  stored: StoredFile | null
  savedAt: Date | null
  values: CertificateValues
  errors: FieldErrors
  options: WizardOptions
  today: string
  onChange: (values: CertificateValues, changed: string) => void
}

/** The file beside the form, so the details can be read from it. */
export function CertificateDetailsStep({ picked, stored, savedAt, values, errors, options, today, onChange }: CertificateDetailsStepProps) {
  // TODO(ocr): auto-fill the form from the file, once a service for it is approved.
  return (
    <StepSection title={ut('steps.details')}>
      <div className="upload-certificate__columns">
        <section aria-label={ut('preview')}>
          <h3 className="record-wizard__heading">{ut('preview')}</h3>
          <UploadedFile picked={picked} stored={stored} savedAt={savedAt} />
          {picked ? <FilePreview picked={picked} /> : <p className="field__hint">{ut('openLater')}</p>}
        </section>
        <section aria-label={ut('information')}>
          <h3 className="record-wizard__heading">{ut('information')}</h3>
          <p className="field__hint">{ut('informationHint')}</p>
          {values.replacesCertificateId !== null ? (
            <p className="field__hint">{ct('certificates.replacing', { type: options.certificateTypes.find((type) => type.code === values.typeCode)?.name ?? '' })}</p>
          ) : null}
          <CertificateFields
            values={values}
            errors={errors}
            options={options}
            types={options.certificateTypes}
            purpose=""
            today={today}
            numberRequired
            onChange={(key, value) => onChange(changeCertificate(values, { [key]: value }, options), key)}
          />
        </section>
      </div>
    </StepSection>
  )
}

function FilePreview({ picked }: { picked: PickedFile }) {
  const name = ht('file.frame', { name: picked.file.name })
  return (
    <div className="file-preview">
      {picked.format === 'PDF' ? (
        <iframe className="file-preview__frame" src={picked.url} title={name} />
      ) : (
        <img className="file-preview__image" src={picked.url} alt={name} />
      )}
    </div>
  )
}
