import { useState } from 'react'
import { Info } from 'lucide-react'
import { Dialog } from '../../../../../../components/Dialog.tsx'
import { FormDialog } from '../../../../../../components/FormDialog.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { ct, personDetail, personName, word } from '../communicationText.ts'
import { SUBJECT_MAX_LENGTH, type ThreadSummary, type UpdateThreadInput } from '../types.ts'

type ThreadDetailsMenuProps = {
  thread: ThreadSummary
  /** PostMessage: rename, close or reopen, and raise to Clinical (the server allows it to the creator or Administrator). */
  canManage: boolean
  canViewClinical: boolean
  onUpdate: (input: UpdateThreadInput) => Promise<string | null>
}

type Open = 'details' | 'rename' | 'raise' | null

/**
 * The thread's details (audience, sensitivity, status, who started it, participants) and its changes: rename, close or
 * reopen, and make Clinical, which can't be undone (B3). The server decides who may change a thread; a refusal is shown.
 */
export function ThreadDetailsMenu({ thread, canManage, canViewClinical, onUpdate }: ThreadDetailsMenuProps) {
  const [open, setOpen] = useState<Open>(null)
  const [subject, setSubject] = useState(thread.subject)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const run = async (input: Omit<UpdateThreadInput, 'version'>) => {
    setBusy(true)
    setError(null)
    const problem = await onUpdate({ version: thread.version, ...input })
    setBusy(false)
    if (problem) {
      setError(problem)
      return false
    }
    setOpen(null)
    return true
  }

  const closed = thread.status === 'Closed'
  return (
    <>
      <button
        type="button"
        className="button button--small print-hidden"
        onClick={() => {
          setError(null)
          setOpen('details')
        }}
      >
        <Info size={16} aria-hidden="true" />
        {ct('details.menu')}
      </button>

      {open === 'details' ? (
        <Dialog
          title={thread.subject}
          onClose={() => setOpen(null)}
          actions={
            <>
              {canManage ? (
                <>
                  <button
                    type="button"
                    className="button"
                    disabled={busy}
                    onClick={() => {
                      setSubject(thread.subject)
                      setError(null)
                      setOpen('rename')
                    }}
                  >
                    {ct('details.rename')}
                  </button>
                  <button type="button" className="button" disabled={busy} onClick={() => void run({ status: closed ? 'Open' : 'Closed' })}>
                    {closed ? ct('details.reopen') : ct('details.close')}
                  </button>
                  {thread.sensitivity === 'Standard' && canViewClinical ? (
                    <button
                      type="button"
                      className="button"
                      disabled={busy}
                      onClick={() => {
                        setError(null)
                        setOpen('raise')
                      }}
                    >
                      {ct('details.raise')}
                    </button>
                  ) : null}
                </>
              ) : null}
              <button type="button" className="button button--primary" onClick={() => setOpen(null)}>
                {ct('details.cancel')}
              </button>
            </>
          }
        >
          <dl className="comm-details">
            <dt>{ct('details.audience')}</dt>
            <dd>{word('audiences', thread.audience)}</dd>
            <dt>{ct('details.sensitivity')}</dt>
            <dd>{word('sensitivity', thread.sensitivity)}</dd>
            <dt>{ct('details.status')}</dt>
            <dd>{closed ? ct('details.statusClosed') : ct('details.statusOpen')}</dd>
            <dt>{ct('details.startedBy')}</dt>
            <dd>
              {personName(thread.createdBy)}, {formatMoment(thread.createdAt)}
            </dd>
            <dt>{ct('details.participants')}</dt>
            <dd>
              <ul className="comm-plain-list">
                {thread.participants.map((person, index) => (
                  <li key={`${person.kind}-${person.userId ?? person.contactId ?? index}`}>
                    {personName(person)}
                    {personDetail(person) ? <span className="comm-muted"> · {personDetail(person)}</span> : null}
                  </li>
                ))}
              </ul>
            </dd>
          </dl>
          {error ? (
            <p className="comm-error" role="alert">
              {error}
            </p>
          ) : null}
        </Dialog>
      ) : null}

      {open === 'rename' ? (
        <FormDialog
          title={ct('details.renameTitle')}
          onSubmit={() => void run({ subject: subject.trim() })}
          onClose={() => setOpen('details')}
          submitLabel={ct('details.save')}
          cancelLabel={ct('details.cancel')}
          busy={busy}
          busyLabel={ct('details.busy')}
          error={error}
          submitDisabled={!subject.trim() || subject.trim() === thread.subject}
        >
          <TextField label={ct('details.subject')} value={subject} onChange={setSubject} maxLength={SUBJECT_MAX_LENGTH} required />
        </FormDialog>
      ) : null}

      {open === 'raise' ? (
        <FormDialog
          title={ct('details.raiseTitle')}
          onSubmit={() => void run({ sensitivity: 'Clinical' })}
          onClose={() => setOpen('details')}
          submitLabel={ct('details.raiseConfirm')}
          cancelLabel={ct('details.cancel')}
          busy={busy}
          busyLabel={ct('details.busy')}
          error={error}
          tone="danger"
        >
          <p>{ct('details.raiseBody')}</p>
        </FormDialog>
      ) : null}
    </>
  )
}
