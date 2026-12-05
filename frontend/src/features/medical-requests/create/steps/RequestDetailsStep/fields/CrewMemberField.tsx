import { useCallback } from 'react'
import { AsyncSearchSelect } from '../../../../../../components/form/AsyncSearchSelect.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey, Limits, type CrewOption } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/**
 * Crew / Employee: searches the client's active crew on the server as you type (name or crew ID). Choosing another
 * crew member clears the assignment, which belongs to the previous one.
 */
export function CrewMemberField() {
  const { values, setValue, errors, services } = useMedicalRequestForm()

  const search = useCallback(
    async (text: string, page: number, signal: AbortSignal) => {
      // The API refuses longer search text; nobody's name or ID is that long anyway.
      const result = await services.crew.search(text.slice(0, Limits.CrewSearchText), page, signal)
      return { items: result.items, hasMore: result.hasMore }
    },
    [services],
  )

  return (
    <AsyncSearchSelect<CrewOption>
      id={fieldControlId(FieldKey.CrewMemberId)}
      label={t('medicalRequests.create.details.crew.label')}
      placeholder={t('medicalRequests.create.details.crew.placeholder')}
      hint={t('medicalRequests.create.details.crew.hint')}
      value={values.crewMember}
      onChange={(crewMember) => {
        if (crewMember?.id !== values.crewMember?.id) {
          setValue('crewMember', crewMember)
          setValue('deploymentId', null)
        }
      }}
      search={search}
      getKey={(crew) => crew.id}
      getLabel={(crew) => crew.displayName}
      renderOption={(crew) => (
        <span className="crew-option">
          <span className="crew-option__name">
            {crew.familyName}, {crew.givenName}
          </span>
          <span className="crew-option__detail">
            {t('medicalRequests.create.details.crew.option', { position: crew.position, employeeNumber: crew.employeeNumber })}
          </span>
        </span>
      )}
      required
      requiredText={t('medicalRequests.create.details.requiredText')}
      error={firstError(errors, FieldKey.CrewMemberId)}
      texts={{
        loading: t('medicalRequests.create.details.crew.searching'),
        noResults: t('medicalRequests.create.details.crew.noResults'),
        loadMore: t('medicalRequests.create.details.crew.loadMore'),
        clear: t('medicalRequests.create.details.crew.clear'),
        failed: t('medicalRequests.create.details.crew.failed'),
        results: (count, hasMore) =>
          hasMore
            ? t('medicalRequests.create.details.crew.resultsMore', { count })
            : t('medicalRequests.create.details.crew.results', { count }),
      }}
    />
  )
}
