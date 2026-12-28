import { FilePenLine, Sparkles, Trash2 } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { RichTextComposer } from '../../../../components/communication/RichTextComposer.tsx'
import { Dialog } from '../../../../components/Dialog.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { formatDate, formatMoment } from '../../create/format.ts'
import '../../detail/tabs/communication/communicationTab.css'
import { composerTexts } from '../../detail/tabs/communication/communicationText.ts'
import { useMessageFiles } from '../../detail/tabs/communication/messages/useMessageFiles.tsx'
import { describeProblem } from '../../services/http.ts'
import '../../tracking/hub/TeamRequestsHubPage.css'
import { useKept } from '../../tracking/hub/useKept.ts'
import type { ClarificationServices } from '../services/index.ts'
import type { ClarificationOptions, ClarificationSaved } from '../types.ts'
import { formProblems, initialForm, toInput, type ClarificationForm, type FormProblem } from './clarificationForm.ts'
import './clarifications.css'
import { clt, respondWithin } from './clarificationText.ts'
import { CrewMiniCard, type ClarifiedRequest } from './CrewMiniCard.tsx'
import { RecipientPicker } from './RecipientPicker.tsx'
import { useClarificationCommand } from './useClarificationCommand.ts'

type SendClarificationDialogProps = {
  request: ClarifiedRequest
  /** The request's approval status. */
  badge: ReactNode
  services: ClarificationServices
  /** May attach files (post-message). */
  canAttach: boolean
  onClose: () => void
  onSent: (saved: ClarificationSaved) => void
  onDraft: (what: 'saved' | 'discarded') => void
  /** Someone else changed the request or asked first: the lists are read again. */
  onChanged: () => void
}

/**
 * Send Clarification Request (Screen 3): one question about one request, to the people chosen. It opens with the
 * user's own draft, if they saved one. Everything it offers comes from the server, which checks it all again.
 */
export function SendClarificationDialog(props: SendClarificationDialogProps) {
  const { request, services, onClose } = props
  const options = useKept(String(request.requestId), (signal) => services.clarifications.options(request.requestId, signal))
  const cannot = options.value?.cannotAskCode ?? null
  if (options.value && !cannot) {
    return <SendForm {...props} loaded={options.value} />
  }
  return (
    <Dialog
      title={clt('send.title')}
      size="wide"
      onClose={onClose}
      actions={
        <button type="button" className="button" onClick={onClose}>
          {clt('send.close')}
        </button>
      }
    >
      <CrewMiniCard request={request} badge={props.badge} />
      {options.error ? (
        <InfoCallout tone="danger">
          <p>{clt('send.loadFailed', { message: options.error })}</p>
          <button type="button" className="button button--small" onClick={options.retry}>
            {clt('send.retry')}
          </button>
        </InfoCallout>
      ) : cannot ? (
        <InfoCallout tone="warning">
          <p>{clt(`send.cannot.${cannot === 'clarification-open' || cannot === 'clarification-limit' || cannot === 'own-request' ? cannot : 'other'}`)}</p>
          {cannot === 'clarification-limit' ? <EscalateButton requestId={request.requestId} /> : null}
        </InfoCallout>
      ) : (
        <p role="status">{clt('send.loading')}</p>
      )}
    </Dialog>
  )
}

function EscalateButton({ requestId }: { requestId: number }) {
  return (
    <button type="button" className="button button--small" onClick={() => navigate(appPaths.requestAction(requestId, 'escalate', 'approvals'))}>
      {clt('send.escalate')}
    </button>
  )
}

type Suggestion = { state: 'idle' | 'loading' } | { state: 'asking'; text: string } | { state: 'failed'; message: string }

function SendForm({ request, badge, services, canAttach, onClose, onSent, onDraft, onChanged, loaded }: SendClarificationDialogProps & { loaded: ClarificationOptions }) {
  const { requestId } = request
  // Read again after a conflict: a newer version, without losing what was typed.
  const [options, setOptions] = useState(loaded)
  const [form, setForm] = useState<ClarificationForm>(() => initialForm(loaded))
  const [missing, setMissing] = useState<ReturnType<typeof formProblems>>({})
  const [suggestion, setSuggestion] = useState<Suggestion>({ state: 'idle' })
  const latest = useRef(form)
  useEffect(() => {
    latest.current = form
  }, [form])
  const { files, uploading, attachment } = useMessageFiles(requestId, services.files, false, loaded.draft?.files ?? [])
  const { busy, problem, clear, run } = useClarificationCommand(['reasonCode', 'message', 'recipientUserIds', 'attachmentIds'], () => {
    onChanged()
    services.clarifications.options(requestId).then(setOptions, () => undefined)
  })

  const change = (patch: Partial<ClarificationForm>) => {
    setForm((current) => ({ ...current, ...patch }))
    setMissing((current) => Object.fromEntries(Object.entries(current).filter(([field]) => !(field in patch))))
    clear()
  }
  const errorOf = (field: 'reasonCode' | 'message' | 'recipientUserIds') => {
    const own: FormProblem | undefined = missing[field]
    return own ? clt(`send.${own.key}`, own.count === undefined ? undefined : { count: own.count }) : problem?.fieldErrors[field]
  }
  const input = () => toInput(form, files.map((file) => file.id))

  const submit = () => {
    const problems = formProblems(form, options.recipients)
    setMissing(problems)
    if (Object.keys(problems).length === 0) {
      void run('send', (key) => services.clarifications.send(requestId, { ...input(), version: options.requestVersion }, key), onSent)
    }
  }

  const suggest = () => {
    const reason = form.reasonCode
    setSuggestion({ state: 'loading' })
    services.templates.get(requestId, reason).then(
      (text) => {
        // Another reason was chosen meanwhile: this text is about the last one.
        if (latest.current.reasonCode !== reason) {
          setSuggestion({ state: 'idle' })
        } else if (latest.current.message.trim() && latest.current.message.trim() !== text.trim()) {
          setSuggestion({ state: 'asking', text })
        } else {
          change({ message: text })
          setSuggestion({ state: 'idle' })
        }
      },
      (error: unknown) => setSuggestion({ state: 'failed', message: describeProblem(error) }),
    )
  }

  const saving = busy !== null
  const reasonMissing = !form.reasonCode
  return (
    <FormDialog
      title={clt('send.title')}
      onSubmit={submit}
      onClose={onClose}
      submitLabel={clt('send.submit')}
      busyLabel={clt('send.busy')}
      cancelLabel={clt('send.cancel')}
      busy={saving}
      error={problem?.message}
      submitDisabled={uploading}
      size="wide"
      extraActions={
        <>
          {options.draft ? (
            <button type="button" className="button" disabled={saving} onClick={() => void run('discard', () => services.clarifications.discardDraft(requestId), () => onDraft('discarded'))}>
              <Trash2 size={16} aria-hidden="true" />
              {clt('send.discardDraft')}
            </button>
          ) : null}
          <button
            type="button"
            className="button"
            disabled={saving || uploading}
            onClick={() => void run('draft', () => services.clarifications.saveDraft(requestId, input()), () => onDraft('saved'))}
          >
            <FilePenLine size={16} aria-hidden="true" />
            {clt(busy === 'draft' ? 'send.savingDraft' : 'send.saveDraft')}
          </button>
        </>
      }
    >
      <CrewMiniCard request={request} badge={badge} />
      <p className="hub__muted hub__note">{clt('send.round', { round: options.round, count: Math.max(0, options.roundsLeft - 1) })}</p>
      {problem?.code === 'clarification-limit' ? <EscalateButton requestId={requestId} /> : null}
      <SelectField
        label={clt('send.reason')}
        placeholder={clt('send.reasonPlaceholder')}
        options={options.reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
        value={form.reasonCode}
        onChange={(reasonCode) => {
          change({ reasonCode })
          setSuggestion({ state: 'idle' })
        }}
        required
        requiredText={clt('send.required')}
        error={errorOf('reasonCode')}
        disabled={saving}
      />
      <div className="clarification-suggest">
        <button type="button" className="button button--small" disabled={saving || reasonMissing || suggestion.state === 'loading'} onClick={suggest}>
          <Sparkles size={14} aria-hidden="true" />
          {clt(suggestion.state === 'loading' ? 'send.suggesting' : 'send.suggest')}
        </button>
        <span className="hub__muted">{clt(reasonMissing ? 'send.suggestNeedsReason' : 'send.suggestHint')}</span>
      </div>
      {suggestion.state === 'asking' ? (
        <div role="alert" className="clarification-replace">
          <span>{clt('send.replace')}</span>
          <button
            type="button"
            className="button button--small"
            onClick={() => {
              change({ message: suggestion.text })
              setSuggestion({ state: 'idle' })
            }}
          >
            {clt('send.replaceYes')}
          </button>
          <button type="button" className="button button--small" onClick={() => setSuggestion({ state: 'idle' })}>
            {clt('send.replaceNo')}
          </button>
        </div>
      ) : suggestion.state === 'failed' ? (
        <p className="comm-error" role="alert">
          {clt('problems.failed', { message: suggestion.message })}
        </p>
      ) : null}
      <RichTextComposer
        label={`${clt('send.message')} *`}
        value={form.message}
        onChange={(message) => change({ message })}
        onSubmit={submit}
        maxLength={options.messageMaxLength}
        texts={composerTexts()}
        placeholder={clt('send.messagePlaceholder')}
        rows={5}
        disabled={saving}
        error={errorOf('message')}
        attachment={canAttach ? { ...attachment, error: attachment.error ?? problem?.fieldErrors.attachmentIds } : undefined}
      />
      <p className="field__hint">{uploading ? clt('send.uploading') : clt('send.messageHint')}</p>

      <InfoCallout title={clt('send.slaTitle')}>
        <p>
          {respondWithin(options)}. {clt('send.due', { time: formatMoment(options.dueAt) })}
        </p>
        <p>{clt('send.target', { date: formatDate(options.targetCompletion), count: options.targetWorkingDays })}</p>
        <p>{clt('send.paused')}</p>
      </InfoCallout>

      <RecipientPicker people={options.recipients} chosen={form.recipientUserIds} onChange={(recipientUserIds) => change({ recipientUserIds })} error={errorOf('recipientUserIds')} disabled={saving} />
      {options.crewUpdateAllowed ? (
        <label className="comm-check">
          <input type="checkbox" checked={form.crewUpdate} disabled={saving} onChange={(event) => change({ crewUpdate: event.target.checked })} />
          <span>
            {clt('send.crewUpdate')}
            <span className="hub__muted clarification-crew-hint">{clt('send.crewUpdateHint')}</span>
          </span>
        </label>
      ) : null}
    </FormDialog>
  )
}
