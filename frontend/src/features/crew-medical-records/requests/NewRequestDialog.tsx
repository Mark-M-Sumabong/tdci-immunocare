import { useState } from 'react'
import { AsyncSearchSelect } from '../../../components/form/AsyncSearchSelect.tsx'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { ht } from '../hub/recordsText.ts'
import type { RecordsService } from '../services/records.ts'
import type { CrewRecordRow } from '../types.ts'
import { qt } from './requestText.ts'

/** `self`: the user prepares the update now. `colleague`: somebody is asked to. */
export type UpdateBy = 'self' | 'colleague'

type NewRequestDialogProps = {
  records: RecordsService
  /** The user can prepare updates, and so chooses who does; otherwise a colleague is asked. */
  preparesUpdates: boolean
  onClose: () => void
  onChosen: (crew: CrewRecordRow, by: UpdateBy) => void
}

const PAGE = 10

/** Who the request is for, and who prepares the update. */
export function NewRequestDialog({ records, preparesUpdates, onClose, onChosen }: NewRequestDialogProps) {
  const [crew, setCrew] = useState<CrewRecordRow | null>(null)
  const [missing, setMissing] = useState(false)
  const [by, setBy] = useState<UpdateBy>(preparesUpdates ? 'self' : 'colleague')
  // Preparing the update answers an open request; asking a second time isn't possible.
  const requested = crew !== null && crew.updateRequested && by === 'colleague'
  return (
    <FormDialog
      title={qt('create.title')}
      description={qt('create.text')}
      onSubmit={() => (crew ? onChosen(crew, by) : setMissing(true))}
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
        {preparesUpdates ? (
          <fieldset className="hub__export-choices">
            <legend className="field__label">{qt('create.by')}</legend>
            {(['self', 'colleague'] as const).map((option) => (
              <label key={option}>
                <input type="radio" name="update-by" value={option} checked={by === option} onChange={() => setBy(option)} />
                {qt(`create.${option}`)}
              </label>
            ))}
          </fieldset>
        ) : null}
      </div>
    </FormDialog>
  )
}
