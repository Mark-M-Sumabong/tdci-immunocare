import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { formatDate } from '../../../../utils/format.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { codeText } from '../../hub/recordsText.ts'
import { CERTIFICATE_LIMITS, expiryRule, type CertificateValues } from '../recordForm.ts'
import type { WizardCertificateType, WizardOptions } from '../types.ts'
import { ct } from '../wizardText.ts'

type CertificateFieldsProps = {
  values: CertificateValues
  errors: FieldErrors
  options: WizardOptions
  /** The types to choose from. */
  types: readonly WizardCertificateType[]
  /** The record's purpose, which decides how long a clearance is valid; '' without one. */
  purpose: string
  today: string
  numberRequired?: boolean
  onChange: <K extends keyof CertificateValues>(key: K, value: CertificateValues[K]) => void
}

/** What a certificate says, typed in by hand. Shared by the wizard and Upload Certificate. */
export function CertificateFields({ values, errors, options, types, purpose, today, numberRequired = false, onChange }: CertificateFieldsProps) {
  const type = options.certificateTypes.find((item) => item.code === values.typeCode)
  const expiry = expiryRule(type, values.issuedOn, purpose, options)
  // The type being changed or replaced stays a choice in every category.
  const choices = type && !types.includes(type) ? [type, ...types] : types
  return (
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
        onChange={(code) => onChange('typeCode', code)}
        error={errors.typeCode?.[0] ?? errors.replacesCertificateId?.[0]}
      />
      <TextField
        id="issuer"
        label={ct('certificates.issuer')}
        required
        requiredText={ct('required')}
        maxLength={CERTIFICATE_LIMITS.issuer}
        value={values.issuer}
        onChange={(typed) => onChange('issuer', typed)}
        error={errors.issuer?.[0]}
      />
      <TextField
        id="number"
        label={ct('certificates.number')}
        required={numberRequired}
        requiredText={ct('required')}
        maxLength={CERTIFICATE_LIMITS.number}
        value={values.number}
        onChange={(typed) => onChange('number', typed)}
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
        onChange={(date) => onChange('issuedOn', date)}
        error={errors.issuedOn?.[0]}
      />
      <TextField
        id="expiresOn"
        type="date"
        label={ct('certificates.expiresOn')}
        min={values.issuedOn || undefined}
        value={values.expiresOn}
        onChange={(date) => onChange('expiresOn', date)}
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
          onChange={(outcome) => onChange('outcome', outcome)}
          error={errors.outcome?.[0]}
        />
      ) : null}
    </div>
  )
}
