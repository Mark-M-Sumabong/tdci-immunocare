import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { MessagesSquare } from 'lucide-react'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { useDocumentViewer, type DocumentContentSource } from '../../useDocumentViewer.tsx'
import { ct, word } from './communicationText.ts'
import { canPostWhenClosed, recordableContacts, takesRecordedMessages, visibleThreads } from './conversation.ts'
import { Composer } from './messages/Composer.tsx'
import { ThreadView } from './messages/ThreadView.tsx'
import { NoteItemDialog, type NoteDialogTarget } from './notes/NoteItemDialog.tsx'
import { NotesActionsDecisionsPanel } from './notes/NotesActionsDecisionsPanel.tsx'
import type { CommunicationServices } from './services/index.ts'
import { CommunicationOptions } from './side/CommunicationOptions.tsx'
import { MentionsPanel } from './side/MentionsPanel.tsx'
import { SystemNotifications } from './side/SystemNotifications.tsx'
import { AudienceFilters } from './threads/AudienceFilters.tsx'
import { NewThreadDialog } from './threads/NewThreadDialog.tsx'
import { RecentThreads } from './threads/RecentThreads.tsx'
import type { Audience, Message, MessageAttachment, Person } from './types.ts'
import { useCommunicationTab } from './useCommunication.ts'
import './communicationTab.css'

/** What the viewer may do here (section 19): the server enforces each one too. */
export type CommunicationPermissions = {
  canPost: boolean
  canRecord: boolean
  canManageNotes: boolean
  canSendExternal: boolean
  canViewClinical: boolean
}

type NotesCommunicationTabProps = {
  requestId: number
  services: CommunicationServices
  permissions: CommunicationPermissions
  /** B8: a closed request keeps Internal Team posts, recorded messages and notes; nothing goes out. */
  closed: boolean
  crewName: string | null
  me: { userId: number; name: string }
}

/**
 * The Notes & Communication tab (Part B): conversations by audience on the left, the open thread with its composer in
 * the middle, and notes, mentions and the outgoing updates on the right. Stacks into one column on small screens.
 */
export function NotesCommunicationTab({ requestId, services, permissions, closed, crewName, me }: NotesCommunicationTabProps) {
  const state = useCommunicationTab(requestId, services)
  const [newThread, setNewThread] = useState(false)
  const [noteTarget, setNoteTarget] = useState<NoteDialogTarget | null>(null)
  const [contacts, setContacts] = useState<Person[]>([])

  // A message's files are read through their message (audited there): the viewer's source carries the message's id.
  const fileMessage = useRef(0)
  const fileSource = useMemo<DocumentContentSource>(
    () => ({ documentContent: (_requestId, attachmentId, disposition, signal) => services.files.content(fileMessage.current, attachmentId, disposition, signal) }),
    [services],
  )
  const viewer = useDocumentViewer(requestId, fileSource)
  const openFile = useCallback(
    (message: Message, file: MessageAttachment) => {
      fileMessage.current = message.id
      viewer.view(file)
    },
    [viewer],
  )
  const downloadFile = useCallback(
    (message: Message, file: MessageAttachment) => {
      fileMessage.current = message.id
      void viewer.download(file)
    },
    [viewer],
  )

  // The request's contacts, for recording a reply on a thread that has none on it: loaded once, only for recorders.
  useEffect(() => {
    if (!permissions.canRecord) {
      return
    }
    const controller = new AbortController()
    services.people.contacts(requestId, controller.signal).then(setContacts, () => setContacts([]))
    return () => controller.abort()
  }, [permissions.canRecord, services, requestId])

  if (state.threads.kind === 'loading') {
    return (
      <Panel title={ct('columnsLabel')} icon={<MessagesSquare size={18} aria-hidden="true" />}>
        <p className="comm-status" role="status">
          {ct('loading')}
        </p>
      </Panel>
    )
  }
  if (state.threads.kind === 'error') {
    return (
      <Panel title={ct('columnsLabel')} icon={<MessagesSquare size={18} aria-hidden="true" />}>
        <InfoCallout tone="danger" title={ct('loadFailed', { message: state.threads.message })}>
          <button type="button" className="button button--small" onClick={state.retry}>
            {ct('retry')}
          </button>
        </InfoCallout>
      </Panel>
    )
  }

  const data = state.threads.value
  const threads = visibleThreads(data.items, state.filter)
  const selected = data.items.find((thread) => thread.id === state.selectedId) ?? null
  const audienceName = state.filter === 'all' || state.filter === 'system' ? null : word('audiences', state.filter)
  const newThreadAudience: Audience = state.filter === 'all' || state.filter === 'system' ? 'InternalTeam' : state.filter

  return (
    <div className="comm-tab">
      {closed ? (
        <InfoCallout tone="info" title={ct('closedNotice')}>
          {null}
        </InfoCallout>
      ) : null}
      <div className="comm-columns">
        <Panel title={ct('threads.title')} icon={<MessagesSquare size={18} aria-hidden="true" />} className="comm-panel comm-column comm-column--threads">
          <AudienceFilters data={data} value={state.filter} onChange={state.setFilter} />
          {state.filter === 'system' ? null : (
            <RecentThreads
              threads={threads}
              audienceName={audienceName}
              selectedId={state.selectedId}
              onSelect={state.select}
              onNewThread={permissions.canPost ? () => setNewThread(true) : null}
            />
          )}
        </Panel>

        <div className="comm-column comm-column--thread">
          {state.filter === 'system' ? (
            <SystemNotifications system={state.system} onRetry={state.retrySystem} />
          ) : selected && state.conversation && state.conversation.threadId === selected.id ? (
            <ThreadView
              thread={selected}
              conversation={state.conversation}
              focusMessageId={state.focusMessageId}
              onFocusDone={state.clearFocus}
              canManageThread={permissions.canPost}
              canViewClinical={permissions.canViewClinical}
              canMarkAsNote={permissions.canManageNotes}
              onUpdateThread={(input) => state.updateThread(selected.id, input)}
              onLoadOlder={state.loadOlder}
              onMarkAsNote={(message, kind) => setNoteTarget({ mode: 'create', kind, source: message })}
              onEdit={state.edit}
              onRetract={state.retract}
              onOpenFile={openFile}
              onDownloadFile={downloadFile}
              composer={
                <Composer
                  key={selected.id}
                  requestId={requestId}
                  thread={selected}
                  services={services}
                  clinicalKeywords={data.clinicalKeywords}
                  canPost={permissions.canPost && selected.status !== 'Closed'}
                  canRecord={permissions.canRecord && takesRecordedMessages(selected) && selected.status !== 'Closed'}
                  recordable={recordableContacts(selected, contacts)}
                  postsRefused={closed && !canPostWhenClosed(selected)}
                  onSend={state.send}
                />
              }
            />
          ) : (
            <Panel title={ct('columnsLabel')} className="comm-panel">
              <p className="comm-status">{ct('thread.choose')}</p>
            </Panel>
          )}
          {viewer.downloadError ? (
            <p className="comm-error" role="alert">
              {viewer.downloadError}
            </p>
          ) : null}
        </div>

        <div className="comm-column comm-column--side">
          <NotesActionsDecisionsPanel
            notes={state.notes}
            canManage={permissions.canManageNotes}
            onAdd={(kind) => setNoteTarget({ mode: 'create', kind, source: null })}
            onEdit={(item) => setNoteTarget({ mode: 'edit', item })}
            onUpdate={state.updateNote}
            onOpenSource={state.openMessage}
            onRetry={state.retryNotes}
          />
          <MentionsPanel mentions={state.mentions} onOpen={state.openNotification} onRetry={state.retryMentions} />
          <CommunicationOptions
            canSendExternal={permissions.canSendExternal}
            canBroadcast={permissions.canPost}
            closed={closed}
            crewName={crewName}
            onSend={state.sendOutgoing}
          />
        </div>
      </div>

      {newThread ? (
        <NewThreadDialog
          requestId={requestId}
          services={services}
          initialAudience={newThreadAudience}
          canViewClinical={permissions.canViewClinical}
          closed={closed}
          onCreate={state.createThread}
          onClose={() => setNewThread(false)}
        />
      ) : null}
      {noteTarget ? (
        <NoteItemDialog
          requestId={requestId}
          services={services}
          target={noteTarget}
          me={me}
          onCreate={state.saveNote}
          onUpdate={state.updateNote}
          onClose={() => setNoteTarget(null)}
        />
      ) : null}
      {viewer.dialog}
    </div>
  )
}
