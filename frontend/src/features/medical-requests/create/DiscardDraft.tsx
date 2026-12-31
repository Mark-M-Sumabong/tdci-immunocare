import { LoaderCircle, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Dialog } from '../../../components/Dialog.tsx'
import { t } from '../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { discardDraft } from './draftDiscarding.ts'
import { useMedicalRequestForm } from './wizard/MedicalRequestFormContext.ts'

/** The page header's Discard Draft (section 14.25), once the request is saved as a draft. It asks first. */
export function DiscardDraft({ onDiscarded }: { onDiscarded: () => void }) {
  const { draft, services, reviewAttach, submission } = useMedicalRequestForm()
  const [asking, setAsking] = useState(false)
  const [discarding, setDiscarding] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)

  if (draft === null) {
    return null
  }

  const close = () => {
    if (!discarding) {
      setAsking(false)
      setProblem(null)
    }
  }

  const discard = async () => {
    setDiscarding(true)
    setProblem(null)
    const result = await discardDraft(services.drafts, draft.id)
    if (result.kind === 'gone') {
      onDiscarded()
      return
    }
    if (result.kind === 'submitted') {
      navigate(appPaths.submitted(result.id), { replace: true })
      return
    }
    setDiscarding(false)
    setProblem(result.message)
  }

  return (
    <>
      <button type="button" className="button" disabled={submission.submitting || reviewAttach.uploading} onClick={() => setAsking(true)}>
        <Trash2 size={16} aria-hidden="true" />
        {t('medicalRequests.create.discardDraft.button')}
      </button>
      {asking ? (
        <Dialog
          title={t('medicalRequests.create.discardDraft.title')}
          onClose={close}
          actions={
            <>
              <button type="button" className="button" disabled={discarding} onClick={close}>
                {t('medicalRequests.create.discardDraft.keep')}
              </button>
              <button type="button" className="button button--danger" disabled={discarding} aria-busy={discarding || undefined} onClick={() => void discard()}>
                {discarding ? <LoaderCircle size={16} className="spin" aria-hidden="true" /> : null}
                {t(discarding ? 'medicalRequests.create.discardDraft.discarding' : 'medicalRequests.create.discardDraft.button')}
              </button>
            </>
          }
        >
          <p>{t('medicalRequests.create.discardDraft.text', { number: draft.requestNumber })}</p>
          {problem ? <p role="alert">{problem}</p> : null}
        </Dialog>
      ) : null}
    </>
  )
}
