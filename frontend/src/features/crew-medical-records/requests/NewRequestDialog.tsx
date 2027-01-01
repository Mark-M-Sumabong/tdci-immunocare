import { useState } from 'react'
import { AsyncSearchSelect } from '../../../components/form/AsyncSearchSelect.tsx'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { ht } from '../hub/recordsText.ts'
import type { RecordsService } from '../services/records.ts'
import type { CrewRecordRow } from '../types.ts'
import { qt } from './requestText.ts'

type NewRequestDialogProps = {
  records: RecordsService
  /** The user prepares updates, which can answer an open request; otherwise a second request isn't possible. */
  preparesUpdates: boolean
  onClose: () => void
  onChosen: (crew: CrewRecordRow) => void
}

const PAGE = 10

/** Who the request is for. What follows is the same as from Quick Access on the records hub. */
export function NewRequestDialog({ records, preparesUpdates, onClose, onChosen }: NewRequestDialogProps) {
  const [crew, setCrew] = useState<CrewRecordRow | null>(null)
  const [missing, setMissing] = useState(false)
  const requested = crew !== null && crew.updateRequested && !preparesUpdates
  return (
    <FormDialog
      title={qt('create.title')}
      description={qt('create.text')}
      onSubmit={() => (crew ? onChosen(crew) : setMissing(true))}
      onClose={onClose}
      submitLabel={qt('create.submit')}
      cancelLabel={qt('create.cancel')}
      submitDisabled={requested}
    >
      {/* The results open over the dialog, so it leaves room for them. */}
      <div className="record-requests__choose">
        <AsyncSearchSelect<CrewRecordRow>
          label={qt('create.crew')}
          placeholder={qt('create.placeholder')}
          required
          requiredText={ht('update.required')}
          value={crew}
          onChange={(chosen) => {
            setCrew(chosen)
            setMissing(false)
          }}
          search={async (text, page, signal) => {
            const found = await records.list({ q: text, sort: 'name', page, pageSize: PAGE }, signal)
            return { items: found.items, hasMore: page * PAGE < found.total }
          }}
          minChars={2}
          getKey={(item) => item.crewId}
          getLabel={(item) => `${item.name} (${item.employeeNumber})`}
          error={missing ? qt('create.missing') : requested ? ht('actions.alreadyRequested') : undefined}
        />
      </div>
    </FormDialog>
  )
}
