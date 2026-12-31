import { ArrowLeft, Eye, FileHeart, FilePlus2, Lock, Save, Trash2 } from 'lucide-react'
import { useRef, useState } from 'react'
import { useSession } from '../../../../auth/sessionContext.ts'
import { Dialog } from '../../../../components/Dialog.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { PillRadioGroup } from '../../../../components/form/PillRadioGroup.tsx'
import { SelectableCardGroup } from '../../../../components/form/SelectableCardGroup.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import { crewInitials, localToday } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { hasErrors } from '../../create/recordForm.ts'
import { recordRights } from '../../hub/recordRights.ts'
import { codeText, ht, MEDICAL_STATUS_TONES, rt, vesselText } from '../../hub/recordsText.ts'
import { apiMedicalSummaryServices, type MedicalSummaryServices } from '../../services/index.ts'
import { DeleteTemplateDialog, SaveTemplateDialog } from './TemplateDialogs.tsx'
import { SECTION_ICONS } from './sectionIcons.ts'
import { SummaryLivePreview } from './SummaryLivePreview.tsx'
import { SummaryReport } from './SummaryReport.tsx'
import { checkForm, startForm, summaryValues, withTemplate, withType, type SummaryForm } from './summaryForm.ts'
import { st, summaryProblem } from './summaryText.ts'
import { MAX_NOTES, SUMMARY_FORMATS, type SummaryPreview, type SummaryTemplate } from './types.ts'
import '../../../medical-requests/create/CreateMedicalRequestPage.css'
import '../../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../../create/CreateMedicalRecordWizard.css'
import '../../hub/CrewMedicalRecordsPage.css'
import './medicalSummary.css'

type SummarySetupPageProps = { crewId: number; services?: MedicalSummaryServices }

/** `/crew-medical-records/{crewId}/summary/new` (crew-medical-records.md, E4): what a medical summary should contain. */
export function SummarySetupPage({ crewId, services = apiMedicalSummaryServices }: SummarySetupPageProps) {
  const start = useKept('start', (signal) => services.summaries.preview(crewId, null, signal))
  return (
    <div className="hub summary-setup">
      <PageHeader
        title={st('title')}
        icon={<FileHeart size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'hub', label: ht('title'), href: appPaths.crewRecords },
          { id: 'summary', label: st('title') },
        ]}
        breadcrumbLabel={st('breadcrumb')}
        onNavigate={navigate}
      />
      <p className="hub__subtitle">{st('subtitle')}</p>
      {start.error ? (
        <InfoCallout tone="danger" title={st('loadFailed')}>
          <p>{start.error}</p>
          <button type="button" className="button button--small" onClick={start.retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : start.value ? (
        <SummarySetup start={start.value} services={services} />
      ) : (
        <p role="status">{st('loading')}</p>
      )}
    </div>
  )
}

type OpenDialog = { kind: 'save' } | { kind: 'delete'; template: SummaryTemplate } | { kind: 'preview' } | null

export function SummarySetup({ start, services }: { start: SummaryPreview; services: MedicalSummaryServices }) {
  const { user } = useSession()
  const canShare = recordRights(user.permissions).shareSummary
  const { crew } = start
  const [form, setForm] = useState<SummaryForm>(() => startForm(start))
  const [errors, setErrors] = useState<FieldErrors>({})
  const [templateId, setTemplateId] = useState('')
  const [dialog, setDialog] = useState<OpenDialog>(null)
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const [note, setNote] = useState<string | null>(null)
  const [templatesVersion, setTemplatesVersion] = useState(0)
  // The same key until there is an answer or the form changes, so a retry after a lost answer makes no second summary.
  const key = useRef<string | null>(null)

  const today = localToday()
  const templates = useKept(`templates-${templatesVersion}`, (signal) => services.templates.list(signal))
  const chosen = templates.value?.items.find((template) => String(template.id) === templateId) ?? null

  // Only the period changes what the server sends: it answers every section, and the page shows the chosen ones.
  const inOrder = !checkForm(form, today).from && !checkForm(form, today).to
  const [period, setPeriod] = useState({ from: form.from, to: form.to })
  if (inOrder && (period.from !== form.from || period.to !== form.to)) setPeriod({ from: form.from, to: form.to })
  const same = period.from === start.content.from && period.to === start.content.to
  const live = useKept(`${period.from}/${period.to}`, (signal) => (same ? Promise.resolve(start) : services.summaries.preview(crew.crewId, period, signal)))
  const preview = live.value ?? start

  const change = (next: SummaryForm) => {
    key.current = null
    setForm(next)
    setErrors({})
    setProblem(null)
    setNote(null)
  }
  const type = start.types.find((option) => option.code === form.type)
  const locked = start.sections.some((section) => section.locked)

  const checked = (): boolean => {
    const wrong = checkForm(form, today)
    setErrors(wrong)
    setProblem(hasErrors(wrong) ? st('problems.fields') : null)
    return !hasErrors(wrong)
  }
  const generate = async () => {
    if (!checked()) return
    setBusy(true)
    key.current ??= crypto.randomUUID()
    try {
      const made = await services.summaries.generate(crew.crewId, summaryValues(form), key.current)
      navigate(appPaths.crewSummary(made.id, form.format), { replace: true })
    } catch (error) {
      if (error instanceof ApiProblem && error.kind !== 'unavailable') key.current = null
      const wrong = error instanceof ApiProblem && error.kind === 'validation' ? error.fieldErrors : {}
      setErrors(wrong)
      setProblem(hasErrors(wrong) ? (wrong.type?.[0] ?? st('problems.fields')) : summaryProblem(error))
      setBusy(false)
    }
  }

  return (
    <div className="summary-setup__layout">
      <div className="create-request__card summary-setup__form">
        <section className="record-wizard__crew" aria-label={st('crew')}>
          <InitialsAvatar initials={crewInitials(crew.name)} size={44} />
          <div className="hub__stack">
            <strong>{crew.name}</strong>
            <span className="hub__muted">{[st('crewId', { id: crew.employeeNumber }), crew.rank, vesselText(crew.vessel)].join(' · ')}</span>
            <span className="records__badges">
              <span className="hub__muted">{st('currentStatus')}</span>
              <StatusBadge label={codeText('medicalStatus', crew.medicalStatus)} tone={MEDICAL_STATUS_TONES[crew.medicalStatus] ?? 'neutral'} />
            </span>
          </div>
        </section>

        {templates.error ? <p className="hub__problem">{st('templates.loadFailed', { message: templates.error })}</p> : null}
        {templates.value && templates.value.items.length > 0 ? (
          <div className="summary-setup__template">
            <SelectField
              id="summaryTemplate"
              label={st('templates.label')}
              placeholder={st('templates.choose')}
              options={templates.value.items.map((template) => ({
                value: String(template.id),
                label: template.available ? template.name : st('templates.unavailable', { name: template.name }),
              }))}
              value={templateId}
              disabled={busy}
              hint={st('templates.hint')}
              onChange={(id) => {
                setTemplateId(id)
                const template = templates.value?.items.find((item) => String(item.id) === id)
                if (template?.available) change(withTemplate(form, template, canShare))
              }}
            />
            {chosen ? (
              <button type="button" className="button button--small" disabled={busy} onClick={() => setDialog({ kind: 'delete', template: chosen })}>
                <Trash2 size={14} aria-hidden="true" />
                {st('templates.delete')}
              </button>
            ) : null}
          </div>
        ) : null}

        <SelectableCardGroup
          name="summaryType"
          label={st('type')}
          required
          requiredText={st('required')}
          columns={2}
          disabled={busy}
          value={form.type}
          error={errors.type?.[0]}
          onChange={(code) => change(withType(form, code, start))}
          options={start.types.map(({ code, available }) => ({
            value: code,
            label: codeText('actions.summary.types', code),
            description: available ? st(`typeHints.${code}`) : st('needsClinical'),
            icon: available ? undefined : <Lock size={18} />,
            disabled: !available,
          }))}
        />

        <fieldset className="summary-setup__dates">
          <legend className="record-wizard__heading">{st('dates')}</legend>
          <p className="field__hint">{st('datesHint')}</p>
          <div className="record-wizard__fields">
            <TextField id="summaryFrom" type="date" label={st('from')} required requiredText={st('required')} max={form.to || today} value={form.from} disabled={busy} error={errors.from?.[0]} onChange={(from) => change({ ...form, from })} />
            <TextField id="summaryTo" type="date" label={st('to')} required requiredText={st('required')} min={form.from || undefined} max={today} value={form.to} disabled={busy} error={errors.to?.[0]} onChange={(to) => change({ ...form, to })} />
          </div>
        </fieldset>

        <SelectableCardGroup
          multiple
          name="summarySections"
          label={st('include')}
          required
          requiredText={st('required')}
          columns={3}
          disabled={busy}
          value={form.sections}
          hint={locked ? st('lockedHint') : undefined}
          error={errors.sections?.[0]}
          onChange={(sections) => change({ ...form, sections })}
          options={start.sections.map(({ code, locked: isLocked }) => {
            const Icon = isLocked ? Lock : SECTION_ICONS[code]
            const needed = type?.required.includes(code) ?? false
            return {
              value: code,
              label: codeText('actions.summary.sections', code),
              description: isLocked ? st('needsClinical') : needed ? st('alwaysIncluded') : undefined,
              icon: <Icon size={18} />,
              // A template may lack a section its type needs, so that one can still be added.
              disabled: isLocked || (needed && form.sections.includes(code)),
            }
          })}
        />

        <PillRadioGroup
          name="summaryFormat"
          label={st('format')}
          required
          requiredText={st('required')}
          disabled={busy}
          value={form.format}
          hint={st(canShare ? `formatHints.${form.format}` : 'cannotShare')}
          onChange={(format) => change({ ...form, format })}
          options={SUMMARY_FORMATS.map((format) => ({ value: format, label: st(`formats.${format}`), disabled: format === 'share' && !canShare }))}
        />

        <TextareaWithCounter
          id="summaryNotes"
          label={st('notes')}
          maxLength={MAX_NOTES}
          rows={3}
          value={form.notes}
          disabled={busy}
          hint={st(start.clinical ? 'notesClinical' : 'notesHint')}
          error={errors.notes?.[0]}
          onChange={(notes) => change({ ...form, notes })}
        />

        <div role="alert">{problem ? <p className="hub__problem">{problem}</p> : null}</div>
        <div role="status">{note ? <p className="hub__note">{note}</p> : null}</div>
        <div className="record-wizard__buttons">
          <button type="button" className="button" disabled={busy} onClick={() => navigate(appPaths.crewRecordInList(crew.crewId, crew.employeeNumber))}>
            <ArrowLeft size={16} aria-hidden="true" />
            {st('back')}
          </button>
          <button type="button" className="button" disabled={busy || !templates.value} onClick={() => (form.sections.length > 0 ? setDialog({ kind: 'save' }) : checked())}>
            <Save size={16} aria-hidden="true" />
            {st('templates.save')}
          </button>
          <button type="button" className="button" disabled={busy || live.busy || live.error !== null} onClick={() => (checked() ? setDialog({ kind: 'preview' }) : undefined)}>
            <Eye size={16} aria-hidden="true" />
            {st('preview.full')}
          </button>
          <button type="button" className="button button--primary" disabled={busy} aria-busy={busy || undefined} onClick={() => void generate()}>
            <FilePlus2 size={16} aria-hidden="true" />
            {st(busy ? 'generating' : 'generate')}
          </button>
        </div>
      </div>

      <div className="summary-setup__side">
        {live.error ? (
          <InfoCallout tone="danger" title={st('preview.failed')}>
            <p>{live.error}</p>
            <button type="button" className="button button--small" onClick={live.retry}>
              {rt('retry')}
            </button>
          </InfoCallout>
        ) : (
          <SummaryLivePreview preview={preview} sections={form.sections} busy={live.busy} />
        )}
      </div>

      {dialog?.kind === 'preview' ? (
        <Dialog
          title={st('preview.fullTitle')}
          size="wide"
          onClose={() => setDialog(null)}
          actions={
            <button type="button" className="button" onClick={() => setDialog(null)}>
              {st('close')}
            </button>
          }
        >
          {/* The browser would focus Close, below the whole report, and open the preview scrolled to its end. */}
          <p className="hub__muted summary-preview__start" tabIndex={-1} ref={(element) => element?.setAttribute('autofocus', '')}>
            {st('preview.notSaved')}
          </p>
          <SummaryReport content={{ ...preview.content, type: form.type }} sections={form.sections} />
        </Dialog>
      ) : null}
      {dialog?.kind === 'save' && templates.value ? (
        <SaveTemplateDialog
          form={form}
          taken={templates.value.items.length}
          max={templates.value.max}
          service={services.templates}
          onClose={() => setDialog(null)}
          onSaved={(name) => {
            setDialog(null)
            setNote(st('templates.saved', { name }))
            setTemplatesVersion((version) => version + 1)
          }}
        />
      ) : null}
      {dialog?.kind === 'delete' ? (
        <DeleteTemplateDialog
          template={dialog.template}
          service={services.templates}
          onClose={() => setDialog(null)}
          onDeleted={() => {
            setDialog(null)
            setTemplateId('')
            setNote(st('templates.deleted', { name: dialog.template.name }))
            setTemplatesVersion((version) => version + 1)
          }}
        />
      ) : null}
    </div>
  )
}
