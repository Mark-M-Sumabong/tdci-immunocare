import { CalendarCheck, Eye, Keyboard, Link2, Pencil, RefreshCw, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Dialog } from '../../../../components/Dialog.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import { useRecordFileViewer } from '../../hub/useRecordFileViewer.tsx'
import { CERTIFICATE_CATEGORIES, certificateValues, EMPTY_CERTIFICATE, inCategory, replacementFor, type CertificateCategory } from '../recordForm.ts'
import type { OpenCertificate, StepProps } from '../StepProps.ts'
import type { DraftCertificate, HeldCertificate } from '../types.ts'
import { ct, DRAFT_CERTIFICATE_TONES, fileErrorText } from '../wizardText.ts'
import { CrewDetails } from './CrewInformationStep.tsx'
import { CertificateForm } from './CertificateForm.tsx'

type CertificatesStepProps = StepProps & {
  form: OpenCertificate
  onForm: (form: OpenCertificate) => void
}

const FEATURES = [
  { id: 'manual', icon: Keyboard },
  { id: 'validity', icon: CalendarCheck },
  { id: 'filing', icon: Link2 },
] as const

export function CertificatesStep({ form, onForm, ...step }: CertificatesStepProps) {
  const { wizard, draft, options, services } = step
  const [category, setCategory] = useState<CertificateCategory>('all')
  // What this crew member needs. Without it the other categories still work.
  const needed = useKept(`needed-${draft.crew.crewId}`, (signal) => services.preview.get(draft.crew.crewId, 'certificates', signal))
  const required = (needed.value?.certificates ?? []).filter((line) => line.required && !line.toBeConfirmed).map((line) => line.typeCode)
  const shown = draft.certificates.filter((certificate) => inCategory(certificate.typeCode, category, required))
  const types = options.certificateTypes.filter((type) => inCategory(type.code, category, required))

  return (
    <StepSection title={ct('steps.certificates')} description={ct('certificates.description')}>
      {draft.mode === 'certificates' ? (
        <CrewDetails crew={draft.crew} disabled={wizard.busy !== null} onChange={() => void wizard.leaveDraft()} />
      ) : null}
      <ul className="record-wizard__features" aria-label={ct('features.label')}>
        {FEATURES.map(({ id, icon: Icon }) => (
          <li key={id}>
            <Icon size={18} aria-hidden="true" />
            <span>
              <strong>{ct(`features.${id}.title`)}</strong>
              <span>{ct(`features.${id}.text`)}</span>
              {id === 'manual' ? <em>{ct('features.ocr')}</em> : null}
            </span>
          </li>
        ))}
      </ul>
      <div className="record-wizard__columns">
        <div className="record-wizard__categories" role="group" aria-label={ct('certificates.categories')}>
          {CERTIFICATE_CATEGORIES.map((id) => (
            <button key={id} type="button" aria-pressed={id === category} onClick={() => setCategory(id)}>
              <span>{ct(`certificates.category.${id}`)}</span>
              <span className="record-wizard__count">{draft.certificates.filter((certificate) => inCategory(certificate.typeCode, id, required)).length}</span>
            </button>
          ))}
          {category === 'required' && needed.error ? <p className="field__error">{ct('certificates.neededFailed')}</p> : null}
        </div>
        <CertificateForm {...step} form={form} onForm={onForm} types={types} />
        <section className="record-wizard__uploaded" aria-labelledby="uploaded-certificates">
          <h3 id="uploaded-certificates" className="record-wizard__heading">
            {ct('certificates.uploaded', { count: draft.certificates.length })}
          </h3>
          {shown.length > 0 ? (
            <ul className="record-wizard__list">
              {shown.map((certificate) => (
                <UploadedCertificate key={certificate.id} certificate={certificate} step={step} form={form} onForm={onForm} />
              ))}
            </ul>
          ) : (
            <p className="hub__muted">{ct(draft.certificates.length > 0 ? 'certificates.noneHere' : 'certificates.none')}</p>
          )}
          {wizard.errors.certificates?.length ? (
            <p className="field__error" role="alert">
              {wizard.errors.certificates[0]}
            </p>
          ) : null}
        </section>
      </div>
      {draft.currentCertificates.length > 0 ? <HeldCertificates {...step} onReplace={(held) => onForm({ editing: null, values: replacementFor(held) })} /> : null}
    </StepSection>
  )
}

function Dates({ issuedOn, expiresOn }: { issuedOn: string; expiresOn: string | null }) {
  return (
    <span className="hub__muted">
      {ct('certificates.issued', { date: formatDate(issuedOn) })} · {expiresOn ? ct('certificates.expires', { date: formatDate(expiresOn) }) : ct('certificates.noExpiry')}
    </span>
  )
}

type UploadedCertificateProps = { certificate: DraftCertificate; step: StepProps; form: OpenCertificate; onForm: (form: OpenCertificate) => void }

function UploadedCertificate({ certificate, step, form, onForm }: UploadedCertificateProps) {
  const [open, setOpen] = useState<'view' | 'remove' | null>(null)
  const [error, setError] = useState<string | null>(null)
  const { wizard, services } = step
  const busy = wizard.busy !== null
  const name = <span className="visually-hidden"> {certificate.typeName}</span>
  const editing = form.editing?.id === certificate.id
  const remove = async () => {
    setOpen(null)
    try {
      await wizard.change((draft) => services.certificates.remove(draft.id, certificate.id))
      if (editing) onForm({ editing: null, values: EMPTY_CERTIFICATE })
    } catch (problem) {
      setError(fileErrorText(problem))
    }
  }
  return (
    <li className={editing ? 'record-wizard__item record-wizard__item--open' : 'record-wizard__item'}>
      <span className="hub__strong">{certificate.typeName}</span>
      <StatusBadge label={ct(`certificates.status.${certificate.status}`)} tone={DRAFT_CERTIFICATE_TONES[certificate.status] ?? 'neutral'} />
      <Dates issuedOn={certificate.issuedOn} expiresOn={certificate.expiresOn} />
      <span className="record-wizard__buttons">
        <button type="button" className="button button--small" onClick={() => setOpen('view')}>
          <Eye size={14} aria-hidden="true" />
          {ct('certificates.view')}
          {name}
        </button>
        <button
          type="button"
          className="button button--small"
          disabled={busy || editing}
          onClick={() =>
            onForm({
              editing: { id: certificate.id, version: certificate.version, fileName: certificate.file?.fileName ?? null },
              values: certificateValues(certificate),
            })
          }
        >
          <Pencil size={14} aria-hidden="true" />
          {ct('certificates.change')}
          {name}
        </button>
        <button type="button" className="button button--small" disabled={busy} onClick={() => setOpen('remove')}>
          <Trash2 size={14} aria-hidden="true" />
          {ct('files.remove')}
          {name}
        </button>
      </span>
      {error ? (
        <p className="field__error" role="alert">
          {error}
        </p>
      ) : null}
      {open === 'view' ? (
        <Dialog
          title={certificate.typeName}
          onClose={() => setOpen(null)}
          actions={
            <button type="button" className="button button--primary" onClick={() => setOpen(null)}>
              {ct('close')}
            </button>
          }
        >
          <dl className="record-wizard__facts">
            <dt>{ct('certificates.issuer')}</dt>
            <dd>{certificate.issuer ?? rt('none')}</dd>
            <dt>{ct('certificates.number')}</dt>
            <dd>{certificate.number ?? rt('none')}</dd>
            <dt>{ct('certificates.issuedOn')}</dt>
            <dd>{formatDate(certificate.issuedOn)}</dd>
            <dt>{ct('certificates.expiresOn')}</dt>
            <dd>{certificate.expiresOn ? formatDate(certificate.expiresOn) : ct('certificates.noExpiry')}</dd>
            {certificate.outcome ? (
              <>
                <dt>{ct('certificates.outcome')}</dt>
                <dd>{codeText('certificateOutcome', certificate.outcome)}</dd>
              </>
            ) : null}
            <dt>{ct('certificates.file')}</dt>
            <dd>{certificate.file?.fileName ?? ct('certificates.noFile')}</dd>
          </dl>
          {certificate.file ? <p className="field__hint">{ct('files.openLater')}</p> : null}
        </Dialog>
      ) : null}
      {open === 'remove' ? (
        <Dialog
          title={ct('certificates.removeTitle')}
          onClose={() => setOpen(null)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setOpen(null)}>
                {ct('keep')}
              </button>
              <button type="button" className="button button--danger" onClick={() => void remove()}>
                {ct('files.remove')}
              </button>
            </>
          }
        >
          <p>{ct('certificates.removeText', { type: certificate.typeName })}</p>
        </Dialog>
      ) : null}
    </li>
  )
}

/** What the crew member holds now. Each stays in use unless a new one replaces it or, in an update, it is withdrawn. */
function HeldCertificates({ wizard, draft, values, options, services, onReplace }: StepProps & { onReplace: (held: HeldCertificate) => void }) {
  const files = useRecordFileViewer(draft.crew.crewId, services.preview)
  const updating = draft.mode === 'update'
  return (
    <section aria-labelledby="held-certificates">
      <h3 id="held-certificates" className="record-wizard__heading">
        {ct('held.title', { count: draft.currentCertificates.length })}
      </h3>
      <p className="field__hint">{ct(updating ? 'held.hintUpdate' : 'held.hint')}</p>
      <ul className="record-wizard__list record-wizard__held">
        {draft.currentCertificates.map((held) => {
          const replaced = draft.certificates.some((certificate) => certificate.replacesCertificateId === held.id)
          const reason = values.withdrawals[held.id]
          const withdrawing = reason !== undefined
          const name = <span className="visually-hidden"> {held.typeName}</span>
          const setReason = (next: string | null) => {
            const rest = Object.fromEntries(Object.entries(values.withdrawals).filter(([id]) => Number(id) !== held.id))
            wizard.setValue('withdrawals', next === null ? rest : { ...rest, [held.id]: next })
          }
          return (
            <li key={held.id} className="record-wizard__item">
              <span className="hub__strong">{held.typeName}</span>
              <StatusBadge label={ct(`certificates.status.${held.status}`)} tone={DRAFT_CERTIFICATE_TONES[held.status] ?? 'neutral'} />
              <Dates issuedOn={held.issuedOn} expiresOn={held.expiresOn} />
              <span>{ct(replaced ? 'held.replaced' : withdrawing ? 'held.withdrawn' : 'held.kept')}</span>
              <span className="record-wizard__buttons">
                {held.hasFile ? (
                  <button type="button" className="button button--small" onClick={() => files.view({ source: 'Certificate', id: held.id, name: held.typeName })}>
                    <Eye size={14} aria-hidden="true" />
                    {ct('files.view')}
                    {name}
                  </button>
                ) : null}
                {replaced || withdrawing ? null : (
                  <button type="button" className="button button--small" disabled={wizard.busy !== null} onClick={() => onReplace(held)}>
                    <RefreshCw size={14} aria-hidden="true" />
                    {ct('held.replace')}
                    {name}
                  </button>
                )}
                {updating && !replaced ? (
                  <button type="button" className="button button--small" disabled={wizard.busy !== null} onClick={() => setReason(withdrawing ? null : '')}>
                    {ct(withdrawing ? 'held.keep' : 'held.withdraw')}
                    {name}
                  </button>
                ) : null}
              </span>
              {withdrawing ? (
                <SelectField
                  id={`withdrawals-${held.id}`}
                  label={ct('held.reason')}
                  placeholder={ct('held.chooseReason')}
                  required
                  requiredText={ct('required')}
                  options={options.withdrawalReasons.map((code) => ({ value: code, label: ct(`held.reasons.${code}`) }))}
                  value={reason}
                  onChange={setReason}
                  error={reason ? undefined : wizard.errors.withdrawals?.[0]}
                />
              ) : null}
            </li>
          )
        })}
      </ul>
      {files.error ? (
        <p className="field__error" role="alert">
          {files.error}
        </p>
      ) : null}
      {files.dialog}
    </section>
  )
}
