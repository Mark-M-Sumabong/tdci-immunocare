import { useState, type ReactNode } from 'react'
import { DetailPanel } from '../../../../components/DetailPanel.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SectionFailed } from '../../../../components/feedback/SectionFailed.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { FilterTabs } from '../../../../components/navigation/FilterTabs.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatMoment } from '../../create/format.ts'
import '../../detail/RequestDetailPage.css'
import { ProfileCard, SchedulingCard } from '../../detail/RequestDetailsTab.tsx'
import { AttachmentChip } from '../../detail/tabs/communication/messages/AttachmentChip.tsx'
import { useMessageFileViewer } from '../../detail/tabs/communication/messages/useMessageFileViewer.tsx'
import { followLink } from '../../list/followLink.ts'
import { useKept } from '../../tracking/hub/useKept.ts'
import type { ApprovalsServices } from '../services/index.ts'
import type { ApprovalItem, BulkAction, ClarificationItem, ClarificationRound, RequestClarifications } from '../types.ts'
import { ClarificationConversation } from './ClarificationConversation.tsx'
import { ClarificationFooter } from './ClarificationFooter.tsx'
import { AnswerTime } from './ClarificationsTable.tsx'
import { clarificationBadge, clt, nameOr } from './clarificationText.ts'
import { CrewMiniCard } from './CrewMiniCard.tsx'
import { RevisionDiff } from './RevisionDiff.tsx'
import { useThreadMessages } from './useThreadMessages.ts'

const TABS = ['clarification', 'request', 'attachments'] as const

type DetailsTab = (typeof TABS)[number]

type ClarificationDetailsPanelProps = {
  item: ClarificationItem
  /** Goes up after every action, so everything here is read again. */
  round: number
  services: ApprovalsServices
  canClarify: boolean
  onSend: (item: ClarificationItem) => void
  onRespond: (item: ClarificationItem, round: ClarificationRound) => void
  onWithdraw: (item: ClarificationItem) => void
  onDecide: (action: BulkAction, request: ApprovalItem) => void
  onClose: () => void
}

/** One clarification: the question, the answer and what changed, with the request's details and the files beside them. */
export function ClarificationDetailsPanel({ item, round, services, canClarify, onSend, onRespond, onWithdraw, onDecide, onClose }: ClarificationDetailsPanelProps) {
  const { requestId, requestNumber } = item.request
  const loaded = useKept(`${requestId}-${round}`, (signal) => services.clarify.clarifications.ofRequest(requestId, signal))
  const all = loaded.value?.requestId === requestId ? loaded.value : null
  const own = all?.rounds.find((candidate) => candidate.id === item.clarificationId) ?? null
  return (
    <DetailPanel
      title={requestNumber}
      subtitle={item.reasonName ?? undefined}
      onClose={onClose}
      closeLabel={clt('details.close')}
      className="hub__preview approvals-preview print-hidden"
      actions={
        <ClarificationFooter
          item={item}
          ready={own !== null}
          canClarify={canClarify && (all?.canAsk ?? true)}
          onSend={() => onSend(item)}
          onRespond={() => (own ? onRespond(item, own) : undefined)}
          onWithdraw={() => onWithdraw(item)}
          onDecide={onDecide}
        />
      }
    >
      {/* Another one starts empty: one request's conversation never stands under another's number. */}
      <PanelBody key={item.clarificationId} item={item} own={own} all={all} error={loaded.error} retry={loaded.retry} round={round} services={services} />
    </DetailPanel>
  )
}

type PanelBodyProps = {
  item: ClarificationItem
  own: ClarificationRound | null
  all: RequestClarifications | null
  error: string | null
  retry: () => void
  round: number
  services: ApprovalsServices
}

function PanelBody({ item, own, all, error, retry, round, services }: PanelBodyProps) {
  const [tab, setTab] = useState<DetailsTab>('clarification')
  const { request } = item
  const draft = item.status === 'Draft'
  const thread = useThreadMessages(own?.threadId ?? null, round, services.clarify.messages)
  const viewer = useMessageFileViewer(request.requestId, services.clarify.files)
  const files = thread.messages.flatMap((message) => (message.attachments ?? []).map((file) => ({ message, file })))
  const known = draft || thread.status === 'loaded'

  return (
    <>
      <CrewMiniCard
        request={request}
        badge={
          <>
            <StatusBadge {...clarificationBadge(item.status)} />
            {item.time?.overdue ? <StatusBadge label={clt('overdue')} tone="danger" /> : null}
          </>
        }
      />
      <FilterTabs
        className="hub__preview-tabs"
        label={clt('details.tabsLabel')}
        activeId={tab}
        tabs={TABS.map((id) => ({ id, label: id === 'attachments' && known ? clt('details.attachmentsCount', { count: files.length }) : clt(`details.tabs.${id}`) }))}
        onChange={setTab}
      />
      <div className="hub__preview-sections">
        {tab === 'clarification' ? (
          <>
            {draft ? <p className="hub__note">{clt('details.draft')}</p> : null}
            <KeyValueList rows={facts(item, own, all)} />
            {!draft && error ? <Failed message={error} onRetry={retry} /> : null}
            {own ? (
              <>
                {own.status !== 'Open' && own.status !== 'Withdrawn' ? (
                  <Panel title={clt('revision.title')}>
                    <RevisionDiff changes={own.changes} />
                  </Panel>
                ) : null}
                <Panel title={clt('conversation.title')}>
                  <ClarificationConversation thread={thread} viewer={viewer} awaiting={own.status === 'Open' ? own.recipientNames : null} />
                  <NotesLink requestId={request.requestId} />
                </Panel>
                {all?.suggestEscalation ? <p className="hub__note">{clt('details.limit')}</p> : null}
              </>
            ) : !draft && !error ? (
              <p role="status">{clt('conversation.loading')}</p>
            ) : null}
          </>
        ) : null}
        {tab === 'request' ? <RequestSections requestId={request.requestId} round={round} services={services} /> : null}
        {tab === 'attachments' ? (
          !known ? (
            <p role="status">{clt('conversation.loading')}</p>
          ) : (
            <>
              {files.length === 0 ? (
                <p className="hub__muted hub__note">{clt('details.noAttachments')}</p>
              ) : (
                <div className="comm-message__files">
                  {files.map(({ message, file }) => (
                    <AttachmentChip
                      key={`${message.id}-${file.id}`}
                      fileName={file.fileName}
                      documentType={file.documentType}
                      sizeBytes={file.sizeBytes}
                      onOpen={() => viewer.openFile(message, file)}
                      onDownload={() => viewer.downloadFile(message, file)}
                    />
                  ))}
                </div>
              )}
              {thread.hasOlder ? <p className="hub__muted hub__note">{clt('details.olderAttachments')}</p> : null}
            </>
          )
        ) : null}
      </div>
      {viewer.dialog}
    </>
  )
}

function facts(item: ClarificationItem, own: ClarificationRound | null, all: RequestClarifications | null) {
  const row = (id: string, value: ReactNode) => ({ id, label: clt(`details.${id}`), value })
  const total = all ? item.round + all.roundsLeft : null
  return [
    row('reason', item.reasonName ?? clt('details.noReason')),
    ...(item.sentAt ? [row('askedBy', clt('details.byAt', { name: nameOr(item.requestedByName), time: formatMoment(item.sentAt) }))] : []),
    ...(own ? [row('sentTo', own.recipientNames.join(', '))] : []),
    ...(item.dueAt ? [row('due', formatMoment(item.dueAt))] : []),
    ...(item.time && !item.answeredAt ? [{ id: 'time', label: clt('time.bar'), value: <AnswerTime time={item.time} /> }] : []),
    ...(item.answeredAt ? [row('answered', clt('details.byAt', { name: nameOr(item.answeredByName), time: formatMoment(item.answeredAt) }))] : []),
    // With another round begun since, what is left counts from that one, so only the round itself is shown.
    row('round', total !== null && own && all && own.round === Math.max(...all.rounds.map((other) => other.round)) ? clt('details.rounds', { round: item.round, total }) : item.round),
  ]
}

function NotesLink({ requestId }: { requestId: number }) {
  const href = appPaths.requestTab(requestId, 'notes', 'clarifications')
  return (
    <a href={href} onClick={(event) => followLink(event, href)}>
      {clt('conversation.openNotes')}
    </a>
  )
}

function Failed({ message, onRetry }: { message: string; onRetry: () => void }) {
  return (
    <InfoCallout tone="danger">
      <p>{clt('conversation.failed', { message })}</p>
      <button type="button" className="button button--small" onClick={onRetry}>
        {clt('send.retry')}
      </button>
    </InfoCallout>
  )
}

/** The request's own details, as the request page shows them: no results and no costs. */
function RequestSections({ requestId, round, services }: { requestId: number; round: number; services: ApprovalsServices }) {
  const preview = useKept(`${requestId}-${round}`, (signal) => services.preview.get(requestId, 'details', signal))
  if (preview.error) {
    return <Failed message={preview.error} onRetry={preview.retry} />
  }
  if (!preview.value) {
    return <p role="status">{clt('send.loading')}</p>
  }
  return (
    <>
      {preview.value.sections.map((section) =>
        section.error ? (
          <SectionFailed key={section.type} message={clt('conversation.failed', { message: '' })} />
        ) : section.type === 'requestInformation' ? (
          <ProfileCard key={section.type} profile={section.data} />
        ) : section.type === 'schedulingPreference' ? (
          <SchedulingCard key={section.type} scheduling={section.data} showRemarks={false} />
        ) : null,
      )}
    </>
  )
}
