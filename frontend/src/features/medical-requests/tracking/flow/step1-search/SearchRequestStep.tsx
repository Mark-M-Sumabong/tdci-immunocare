import { useEffect, useRef, useState } from 'react'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { rememberListAddress } from '../../../../../routes/listReturn.ts'
import { useKept } from '../../hub/useKept.ts'
import type { TrackingServices } from '../../services/index.ts'
import { ft } from '../flowText.ts'
import { lastTracked } from '../lastTracked.ts'
import { TrackFlowLayout } from '../TrackFlowLayout.tsx'
import { QuickTrackCard } from './QuickTrackCard.tsx'
import { EMPTY_SEARCH, outcomeOf, readSearch, searchParameters, writeSearch, type Asked, type SearchForm } from './searchQuery.ts'
import { SearchRequestCard } from './SearchRequestCard.tsx'
import { SearchResultCard } from './SearchResultCard.tsx'

const VALUE_ID = 'track-search-value'

/** Step 1 (medical-request-tracking.md, Module C2): the search, the Quick Track lists and what was found. What was asked lives in the address. */
export function SearchRequestStep({ services }: { services: TrackingServices }) {
  const [start] = useState(() => readSearch(window.location.search))
  const [form, setForm] = useState<SearchForm>(start.form)
  const [asked, setAsked] = useState<Asked>(start.asked)
  // Asking the same again searches again.
  const [round, setRound] = useState(0)

  // Replace, not push: Back from step 2 returns to this address with the search, not to every search before it.
  useEffect(() => {
    const search = writeSearch(asked)
    window.history.replaceState(null, '', `${appPaths.track}${search ? `?${search}` : ''}`)
    rememberListAddress('track', search)
  }, [asked])

  const ask = (next: Asked) => {
    setAsked(next)
    setRound((count) => count + 1)
  }

  const options = useKept('options', (signal) => services.requests.filterOptions(signal))
  const quickTrack = useKept('quick-track', (signal) => services.quickTrack.get(signal))
  // Another page of the same question keeps the last one on screen; an answer never stands under another question.
  const question = JSON.stringify([asked && writeSearch({ ...asked, page: 1 }), round])
  const answer = useKept(JSON.stringify([question, asked?.page]), async (signal) => ({
    question,
    outcome:
      asked === null
        ? null
        : outcomeOf(
            asked.kind === 'search'
              ? await services.search.search(searchParameters(asked.form, asked.page), signal)
              : await services.requests.list({ scope: 'accessible', preset: asked.preset, page: asked.page }, signal),
          ),
  }))
  const outcome = answer.value?.question === question ? answer.value.outcome : null

  // On small screens the answer is far below what was pressed. An address opened with a search starts at the top.
  const result = useRef<HTMLDivElement>(null)
  const answered = round > 0 && !answer.busy
  useEffect(() => {
    if (answered) {
      result.current?.scrollIntoView({ block: 'nearest' })
    }
  }, [answered, question])

  // A page past the end (requests moved on, or an old link): the last one that has rows.
  if (asked && !answer.busy && outcome?.kind === 'list') {
    const pages = Math.max(1, Math.ceil(outcome.list.total / outcome.list.pageSize))
    if (asked.page > pages) {
      setAsked({ ...asked, page: pages })
    }
  }

  // A crew member from an address gets their name from the requests found.
  const found = outcome?.kind === 'match' ? outcome.request.crew : outcome?.kind === 'list' ? outcome.list.items[0]?.crew : undefined
  if (form.crew && !form.crew.name && found?.id === form.crew.id) {
    setForm({ ...form, crew: { id: found.id, name: found.name, code: found.code } })
  }

  const focusValue = () => {
    const input = document.getElementById(VALUE_ID)
    if (input instanceof HTMLInputElement) {
      input.focus()
      input.select()
    }
  }

  return (
    <TrackFlowLayout step="search" requestId={outcome?.kind === 'match' ? outcome.request.id : lastTracked()} subtitle={ft('search.subtitle')}>
      <div className="track__search">
        <SearchRequestCard
          valueId={VALUE_ID}
          form={form}
          onChange={setForm}
          options={options.value}
          optionsError={options.error !== null}
          requests={services.requests}
          busy={answer.busy && asked?.kind === 'search'}
          onSearch={() => ask({ kind: 'search', form, page: 1 })}
          onClear={() => {
            setForm(EMPTY_SEARCH)
            setAsked(null)
            focusValue()
          }}
        />
        <QuickTrackCard
          quickTrack={quickTrack}
          active={asked?.kind === 'preset' ? asked.preset : null}
          onOpen={(preset) => ask({ kind: 'preset', preset, page: 1 })}
        />
      </div>
      {asked ? (
        <div ref={result} className="track__answer">
          <SearchResultCard
            asked={asked}
            outcome={outcome}
            busy={answer.busy}
            error={answer.error}
            onRetry={answer.retry}
            onPage={(page) => setAsked({ ...asked, page })}
            // The search stays in the form, ready to change.
            onTrackAnother={() => {
              setAsked(null)
              focusValue()
            }}
          />
        </div>
      ) : null}
    </TrackFlowLayout>
  )
}
