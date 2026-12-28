import { useCallback, useMemo, useRef, type ReactNode } from 'react'
import { useDocumentViewer, type DocumentContentSource } from '../../../useDocumentViewer.tsx'
import type { MessageFilesService } from '../services/messageFilesService.ts'
import type { Message, MessageAttachment } from '../types.ts'

export type MessageFileViewer = {
  openFile: (message: Message, file: MessageAttachment) => void
  downloadFile: (message: Message, file: MessageAttachment) => void
  downloadError: string | null
  dialog: ReactNode
}

/** View and Download for messages' files. A file is read through its message (audited there), so the source carries the message's id. */
export function useMessageFileViewer(requestId: number, service: Pick<MessageFilesService, 'content'>): MessageFileViewer {
  const fileMessage = useRef(0)
  const source = useMemo<DocumentContentSource>(
    () => ({ documentContent: (_requestId, attachmentId, disposition, signal) => service.content(fileMessage.current, attachmentId, disposition, signal) }),
    [service],
  )
  const viewer = useDocumentViewer(requestId, source)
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
  return { openFile, downloadFile, downloadError: viewer.downloadError, dialog: viewer.dialog }
}
