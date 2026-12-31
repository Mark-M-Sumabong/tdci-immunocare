import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { ImpactChecklist } from '../../../medical-requests/detail/actions/ImpactChecklist.tsx'
import type { WizardOptions } from '../../create/types.ts'
import { ct } from '../../create/wizardText.ts'
import type { RecordUpdate } from './types.ts'
import { updateChecks, updateCheckText, upt } from './updateForm.ts'

type UpdateChecksProps = { update: RecordUpdate; options: WizardOptions | null; withDocuments: boolean; note?: string | null }

/** The server's checks of the saved update. They can't tell whether a paper is genuine. */
export function UpdateChecks({ update, options, withDocuments, note }: UpdateChecksProps) {
  return (
    <div className="record-wizard__validation">
      <ImpactChecklist
        title={upt('information.validation')}
        checks={update.validation ? updateChecks(update, withDocuments) : null}
        error={update.stale ? upt('problems.stale-record') : null}
        describe={(check) => updateCheckText(check, options)}
        empty=""
      />
      {note ? <p className="field__hint">{note}</p> : null}
      <InfoCallout tone="info">
        <p>{ct('check.limits')}</p>
      </InfoCallout>
    </div>
  )
}
