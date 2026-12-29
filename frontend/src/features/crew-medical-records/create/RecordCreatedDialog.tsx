import { CheckCircle2 } from 'lucide-react'
import { Dialog } from '../../../components/Dialog.tsx'
import { KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import { codeText } from '../hub/recordsText.ts'
import type { RecordCreated, RecordDraft } from './types.ts'
import { ct, purposeName } from './wizardText.ts'

type RecordCreatedDialogProps = {
  created: RecordCreated
  /** The draft it was made from. */
  draft: RecordDraft
  createdBy: string
}

/** What was created. Closing it goes to the hub: the draft is gone, so there is no form to return to. */
export function RecordCreatedDialog({ created, draft, createdBy }: RecordCreatedDialogProps) {
  const toHub = () => navigate(appPaths.crewRecordInList(created.crewId, draft.crew.employeeNumber), { replace: true })
  const kind = draft.mode === 'certificates' ? 'certificates' : draft.mode === 'update' ? 'update' : 'create'
  return (
    <Dialog
      title={ct(`created.title.${kind}`)}
      onClose={toHub}
      actions={
        <>
          <button type="button" className="button" onClick={() => navigate(appPaths.crewRecord(created.crewId), { replace: true })}>
            {ct('created.view')}
          </button>
          <button type="button" className="button" onClick={() => navigate(appPaths.crewRecordNew(), { replace: true })}>
            {ct('created.another')}
          </button>
          <button type="button" className="button button--primary" onClick={toHub}>
            {ct('created.hub')}
          </button>
        </>
      }
    >
      <p className="record-wizard__created">
        <CheckCircle2 size={20} aria-hidden="true" />
        {ct(`created.text.${kind}`)}
      </p>
      <KeyValueList
        rows={[
          { id: 'number', label: ct('created.number'), value: created.recordNumber },
          { id: 'crewId', label: ct('crew.id'), value: draft.crew.employeeNumber },
          { id: 'crew', label: ct('created.crew'), value: draft.crew.name },
          {
            id: 'type',
            label: ct('created.type'),
            value: kind === 'certificates' ? codeText('create.mode', kind) : draft.purpose ? purposeName(draft.purpose, draft.purposeOtherText ?? '') : null,
          },
          { id: 'on', label: ct('created.on'), value: formatMoment(created.createdAt) },
          { id: 'by', label: ct('created.by'), value: createdBy },
        ]}
      />
    </Dialog>
  )
}
