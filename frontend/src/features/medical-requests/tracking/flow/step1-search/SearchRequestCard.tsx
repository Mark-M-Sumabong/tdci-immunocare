import { Eraser, Search } from 'lucide-react'
import { useCallback, useId, useState, type FormEvent } from 'react'
import { AsyncSearchSelect } from '../../../../../components/form/AsyncSearchSelect.tsx'
import '../../../../../components/form/form.css'
import { Panel } from '../../../../../components/Panel.tsx'
import { HUB_MAX_SEARCH, HUB_MIN_SEARCH, HUB_STATUSES, HUB_STATUS_GROUPS, type HubStatus } from '../../hub/hubQuery.ts'
import { ht, hubStatusLabel } from '../../hub/hubText.ts'
import type { TrackingListService } from '../../services/requestList.ts'
import { SEARCH_BY, type SearchBy, type TrackingFilterOptions } from '../../types.ts'
import { ft } from '../flowText.ts'
import { searchProblem, type CrewChoice, type SearchForm } from './searchQuery.ts'

type SearchRequestCardProps = {
  /** The value box's id, so the step can return the focus to it. */
  valueId: string
  form: SearchForm
  onChange: (form: SearchForm) => void
  /** Null while loading; the filters then hold only what the address says. */
  options: TrackingFilterOptions | null
  optionsError: boolean
  /** Finds the crew members with a request the user can open. */
  requests: TrackingListService
  busy: boolean
  onSearch: () => void
  onClear: () => void
}

/** Search By with its value, or filters, or both. Nothing is searched until Track Request. */
export function SearchRequestCard({ valueId, form, onChange, options, optionsError, requests, busy, onSearch, onClear }: SearchRequestCardProps) {
  const id = useId()
  // Problems show from the first Track Request on, and then follow what is typed.
  const [tried, setTried] = useState(false)
  const problem = tried ? searchProblem(form) : null
  const set = (patch: Partial<SearchForm>) => onChange({ ...form, ...patch })

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const found = searchProblem(form)
    setTried(found !== null)
    if (found) {
      document.getElementById(found.field === 'value' ? valueId : `${id}-from`)?.focus()
    } else {
      onSearch()
    }
  }

  return (
    <Panel title={ft('search.title')} icon={<Search size={18} aria-hidden="true" />} className="track__search-card">
      <form role="search" aria-label={ft('search.title')} noValidate onSubmit={submit}>
        <div className="track__by">
          <div className="field">
            <label className="field__label" htmlFor={`${id}-by`}>
              {ft('search.by')}{' '}
              <span className="field__required" aria-hidden="true">
                *
              </span>
              <span className="visually-hidden"> ({ft('search.required')})</span>
            </label>
            <select id={`${id}-by`} className="field__control" value={form.by} onChange={(event) => set({ by: event.target.value as SearchBy })}>
              {SEARCH_BY.map((by) => (
                <option key={by} value={by}>
                  {ft(`search.byOptions.${by}`)}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label className="field__label" htmlFor={valueId}>
              {ft(`search.byOptions.${form.by}`)}
            </label>
            <input
              id={valueId}
              type="search"
              className="field__control"
              value={form.value}
              maxLength={HUB_MAX_SEARCH}
              placeholder={ft(`search.placeholder.${form.by}`)}
              autoComplete="off"
              aria-invalid={problem?.field === 'value' ? true : undefined}
              aria-describedby={problem?.field === 'value' ? `${id}-value-error` : undefined}
              onChange={(event) => set({ value: event.target.value })}
            />
            {problem?.field === 'value' ? (
              <p id={`${id}-value-error`} className="field__error" role="alert">
                {ft(`search.problems.${problem.key}`, { count: HUB_MIN_SEARCH })}
              </p>
            ) : null}
          </div>
        </div>

        <fieldset className="track__filters">
          <legend>{ft('search.filters')}</legend>
          <CrewFilter value={form.crew} requests={requests} onChange={(crew) => set({ crew })} />
          <Choice
            id={`${id}-service`}
            label={ht('filters.serviceType')}
            all={ht('filters.allServiceTypes')}
            items={options?.serviceTypes ?? []}
            value={form.serviceType}
            onChange={(serviceType) => set({ serviceType })}
          />
          <Choice
            id={`${id}-clinic`}
            label={ht('filters.clinic')}
            all={ht('filters.allClinics')}
            items={options?.clinics ?? []}
            value={form.clinicId}
            onChange={(clinicId) => set({ clinicId })}
          />
          <div className="field">
            <label className="field__label" htmlFor={`${id}-status`}>
              {ft('search.status')}
            </label>
            <select id={`${id}-status`} className="field__control" value={form.status} onChange={(event) => set({ status: event.target.value as HubStatus | '' })}>
              <option value="">{ht('filters.allStatuses')}</option>
              <optgroup label={ht('filters.statusGroups')}>
                {HUB_STATUS_GROUPS.map((status) => (
                  <option key={status} value={status}>
                    {hubStatusLabel(status)}
                  </option>
                ))}
              </optgroup>
              <optgroup label={ht('filters.statuses')}>
                {HUB_STATUSES.map((status) => (
                  <option key={status} value={status}>
                    {hubStatusLabel(status)}
                  </option>
                ))}
              </optgroup>
            </select>
          </div>
          {(['from', 'to'] as const).map((end) => (
            <div key={end} className="field">
              <label className="field__label" htmlFor={`${id}-${end}`}>
                {ft(`search.${end}`)}
              </label>
              <input
                id={`${id}-${end}`}
                type="date"
                className="field__control"
                value={form[end]}
                aria-invalid={problem?.field === 'dates' ? true : undefined}
                aria-describedby={problem?.field === 'dates' ? `${id}-dates-error` : undefined}
                onChange={(event) => set({ [end]: event.target.value })}
              />
            </div>
          ))}
          {problem?.field === 'dates' ? (
            <p id={`${id}-dates-error`} className="field__error track__wide" role="alert">
              {ft('search.problems.dates')}
            </p>
          ) : null}
          {optionsError ? <p className="hub__problem track__wide">{ht('filters.optionsFailed')}</p> : null}
          <label className="track__mine track__wide">
            <input type="checkbox" checked={form.mine} onChange={(event) => set({ mine: event.target.checked })} />
            {ft('search.mine')}
          </label>
        </fieldset>

        <div className="track__buttons">
          <button
            type="button"
            className="button"
            onClick={() => {
              setTried(false)
              onClear()
            }}
          >
            <Eraser size={16} aria-hidden="true" />
            {ft('search.clear')}
          </button>
          <button type="submit" className="button button--primary" disabled={busy}>
            <Search size={16} aria-hidden="true" />
            {busy ? ft('search.submitting') : ft('search.submit')}
          </button>
        </div>
      </form>
    </Panel>
  )
}

type ChoiceProps = {
  id: string
  label: string
  all: string
  items: readonly { id: number; name: string }[]
  value: number | null
  onChange: (value: number | null) => void
}

/** A filter by name. One from an address whose name isn't known (still loading, or no longer the user's) keeps its place. */
function Choice({ id, label, all, items, value, onChange }: ChoiceProps) {
  const shown = value !== null && !items.some((item) => item.id === value) ? [...items, { id: value, name: `#${value}` }] : items
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      <select id={id} className="field__control" value={value ?? ''} onChange={(event) => onChange(event.target.value ? Number(event.target.value) : null)}>
        <option value="">{all}</option>
        {shown.map((item) => (
          <option key={item.id} value={item.id}>
            {item.name}
          </option>
        ))}
      </select>
    </div>
  )
}

/**
 * Crew / Employee, found among the crew members whose requests the user can open: the hub's By Crew list. Create
 * Request's crew lookup needs a permission that approvers and medical officers don't have.
 */
function CrewFilter({ value, requests, onChange }: { value: CrewChoice | null; requests: TrackingListService; onChange: (crew: CrewChoice | null) => void }) {
  const search = useCallback(
    async (text: string, page: number, signal: AbortSignal) => {
      const { groups, total, pageSize } = await requests.list({ scope: 'accessible', groupBy: 'crew', q: text.slice(0, HUB_MAX_SEARCH), page }, signal)
      return { items: (groups ?? []).map(({ key, name, code }) => ({ id: key, name, code: code ?? '' })), hasMore: page * pageSize < total }
    },
    [requests],
  )
  return (
    <AsyncSearchSelect<CrewChoice>
      label={ft('search.crew')}
      placeholder={ft('search.crewPlaceholder')}
      value={value}
      onChange={onChange}
      search={search}
      minChars={HUB_MIN_SEARCH}
      getKey={(crew) => crew.id}
      getLabel={(crew) => (crew.name ? `${crew.name} (${crew.code})` : ft('search.crewUnknown', { id: crew.id }))}
      texts={{
        loading: ft('search.crewTexts.searching'),
        noResults: ft('search.crewTexts.noResults'),
        loadMore: ft('search.crewTexts.loadMore'),
        clear: ft('search.crewTexts.clear'),
        failed: ft('search.crewTexts.failed'),
        results: (count, hasMore) => ft(hasMore ? 'search.crewTexts.resultsMore' : 'search.crewTexts.results', { count }),
        typeMore: (count) => ft('search.crewTexts.typeMore', { count }),
      }}
    />
  )
}
