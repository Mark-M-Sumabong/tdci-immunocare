import { useState } from 'react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { AsyncSearchSelect } from '../../../../../components/form/AsyncSearchSelect.tsx'
import { SelectField } from '../../../../../components/form/SelectField.tsx'
import { dt } from '../../../detail/detailText.ts'
import { HUB_MIN_SEARCH } from '../../hub/hubQuery.ts'
import { hubStatusLabel } from '../../hub/hubText.ts'
import type { TrackingCommandService } from '../../services/commands.ts'
import type { TrackingListService } from '../../services/requestList.ts'
import { LINK_TYPES, type LinkType, type TrackingItem, type TrackingLink } from '../../types.ts'
import { ft, relationLabel } from '../flowText.ts'
import type { ActionDone } from './relatedActions.ts'
import { useTrackingCommand } from './useTrackingCommand.ts'

type LinkRequestFormProps = {
  id: number
  crewId: number
  requests: TrackingListService
  service: TrackingCommandService
  onClose: () => void
  onDone: (done: ActionDone) => void
  onChanged: () => void
}

/** Link to Other Request (decision 8): what this request is to another one the user can open. */
export function LinkRequestForm({ id, crewId, requests, service, onClose, onDone, onChanged }: LinkRequestFormProps) {
  const [type, setType] = useState<LinkType>('Related')
  const [other, setOther] = useState<TrackingItem | null>(null)
  const { busy, error, fieldErrors, setFieldErrors, run } = useTrackingCommand(['requestId', 'type'], onChanged)
  const sameCrew = type !== 'Related'

  const submit = async () => {
    if (!other) {
      setFieldErrors({ requestId: ft('actions.link.choose') })
      return
    }
    const input = { requestId: other.id, type }
    if (await run(input, (key) => service.link(id, input, key))) {
      onDone({ kind: 'linked' })
    }
  }

  return (
    <FormDialog
      title={ft('view.shortcuts.link')}
      description={<p>{ft('actions.link.text')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ft('actions.link.submit')}
      busyLabel={ft('actions.link.busy')}
      cancelLabel={ft('actions.close')}
      busy={busy}
      error={error}
    >
      <SelectField
        label={ft('actions.link.type')}
        options={LINK_TYPES.map((value) => ({ value, label: ft(`actions.link.types.${value}`) }))}
        value={type}
        onChange={(value) => {
          const next = LINK_TYPES.find((known) => known === value) ?? 'Related'
          setType(next)
          setFieldErrors({})
          if (next !== 'Related' && other && other.crew.id !== crewId) {
            setOther(null)
          }
        }}
        hint={sameCrew ? ft('actions.link.sameCrew') : undefined}
        error={fieldErrors.type}
        disabled={busy}
      />
      <AsyncSearchSelect<TrackingItem>
        // The results depend on the type: searched again from the start.
        key={sameCrew ? 'crew' : 'all'}
        label={ft('actions.link.request')}
        placeholder={ft('actions.link.placeholder')}
        value={other}
        onChange={(next) => {
          setOther(next)
          setFieldErrors({})
        }}
        search={async (text, page, signal) => {
          const list = await requests.list({ scope: 'accessible', q: text.trim() || undefined, crewId: sameCrew ? crewId : null, page, pageSize: 10 }, signal)
          return { items: list.items.filter((item) => item.id !== id), hasMore: page * list.pageSize < list.total }
        }}
        // One crew member's requests are few enough to list at once.
        minChars={sameCrew ? 0 : HUB_MIN_SEARCH}
        getKey={(item) => item.id}
        getLabel={(item) => item.requestNumber}
        renderOption={(item) => (
          <span className="hub__stack">
            <span className="hub__strong">{item.requestNumber}</span>
            <span className="hub__muted">{[item.crew.name, item.serviceType.name, hubStatusLabel(item.status)].join(' · ')}</span>
          </span>
        )}
        required
        requiredText={dt('decision.required')}
        error={fieldErrors.requestId}
        disabled={busy}
      />
    </FormDialog>
  )
}

type LinkedRequestsListProps = {
  id: number
  links: readonly TrackingLink[]
  service: TrackingCommandService
  onDone: (done: ActionDone) => void
  onChanged: () => void
}

/** The links there are, each with Remove, which asks first. Its question is a dialog of its own, over the page. */
export function LinkedRequestsList({ id, links, service, onDone, onChanged }: LinkedRequestsListProps) {
  const [removing, setRemoving] = useState<TrackingLink | null>(null)
  const { busy, error, run } = useTrackingCommand([], onChanged)
  if (links.length === 0) {
    return null
  }
  const remove = async (link: TrackingLink) => {
    if (await run(link.linkId, (key) => service.unlink(id, link.linkId, key))) {
      setRemoving(null)
      onDone({ kind: 'unlinked' })
    }
  }
  return (
    <section className="form-panel" aria-label={ft('view.links')}>
      <h3 className="request-details__subheading">{ft('view.links')}</h3>
      <ul className="hub__preview-list">
        {links.map((link) => (
          <li key={link.linkId}>
            <span>
              {relationLabel(link.relation)} <span className="hub__strong">{link.requestNumber}</span>
            </span>
            <button
              type="button"
              className="button button--small"
              onClick={() => setRemoving(link)}
              aria-label={ft('actions.link.removeNamed', { number: link.requestNumber })}
            >
              {ft('actions.link.remove')}
            </button>
          </li>
        ))}
      </ul>
      {removing ? (
        <FormDialog
          title={ft('actions.link.removeTitle')}
          description={<p>{ft('actions.link.removeText', { number: removing.requestNumber })}</p>}
          onSubmit={() => void remove(removing)}
          onClose={() => setRemoving(null)}
          submitLabel={ft('actions.link.remove')}
          busyLabel={ft('actions.link.removing')}
          cancelLabel={ft('actions.close')}
          busy={busy}
          error={error}
          tone="danger"
        >
          {null}
        </FormDialog>
      ) : null}
    </section>
  )
}
