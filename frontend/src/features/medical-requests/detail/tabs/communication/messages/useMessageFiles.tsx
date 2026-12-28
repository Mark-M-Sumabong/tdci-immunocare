import { useCallback, useMemo, useRef, useState } from 'react'
import type { ComposerAttachment } from '../../../../../../components/communication/RichTextComposer.tsx'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { AttachmentLimits } from '../../../../types/medicalRequest.ts'
import { ct, problemText } from '../communicationText.ts'
import type { MessageFilesService } from '../services/messageFilesService.ts'
import { MAX_FILES_PER_MESSAGE, type DocumentType, type MessageFile } from '../types.ts'
import { AttachmentChip } from './AttachmentChip.tsx'
import { LoadOnMount } from './LoadOnMount.tsx'

type Upload = { key: string; name: string; size: number; state: 'uploading' } | { key: string; name: string; size: number; state: 'failed'; message: string }

/** What a chosen file shows; one kept with a draft has no more than this. */
export type ChosenFile = Pick<MessageFile, 'id' | 'fileName' | 'documentType' | 'sizeBytes'>

export type MessageFiles<T extends ChosenFile> = {
  files: readonly T[]
  setFiles: (files: readonly T[]) => void
  /** A file is still on its way: sending waits for it. */
  uploading: boolean
  /** The composer's Attach part. */
  attachment: ComposerAttachment
}

/**
 * The files of a message being written: uploaded as they are chosen, with a document type, at most 5. A Standard
 * conversation can't take clinical ones (B3), so their types aren't offered.
 */
export function useMessageFiles<T extends ChosenFile = MessageFile>(
  requestId: number,
  service: MessageFilesService,
  clinical: boolean,
  initial: readonly (T | MessageFile)[] = [],
): MessageFiles<T | MessageFile> {
  const [files, setFiles] = useState<readonly (T | MessageFile)[]>(initial)
  const [uploads, setUploads] = useState<Upload[]>([])
  const [types, setTypes] = useState<DocumentType[] | null>(null)
  const [typesError, setTypesError] = useState<string | null>(null)
  const [typeId, setTypeId] = useState('')
  const [fileError, setFileError] = useState<string | undefined>(undefined)
  const uploadCounter = useRef(0)

  // The document types, loaded once the files are first wanted.
  const loadTypes = useCallback(() => {
    if (types !== null) {
      return
    }
    service.documentTypes(requestId).then(
      (value) => setTypes(value),
      (problem) => setTypesError(problemText(problem)),
    )
  }, [types, service, requestId])
  const usableTypes = useMemo(() => (types ?? []).filter((type) => clinical || !type.clinical), [types, clinical])
  const uploading = uploads.some((upload) => upload.state === 'uploading')

  const addFiles = (chosen: File[]) => {
    setFileError(undefined)
    const type = Number(typeId)
    if (!type) {
      setFileError(ct('composer.files.chooseType'))
      return
    }
    if (files.length + uploads.filter((upload) => upload.state === 'uploading').length + chosen.length > MAX_FILES_PER_MESSAGE) {
      setFileError(ct('composer.files.tooMany'))
      return
    }
    for (const file of chosen) {
      uploadCounter.current += 1
      const key = `upload-${uploadCounter.current}`
      setUploads((list) => [...list, { key, name: file.name, size: file.size, state: 'uploading' }])
      service.upload(requestId, file, type).then(
        (uploaded) => {
          setUploads((list) => list.filter((upload) => upload.key !== key))
          setFiles((list) => [...list, uploaded])
        },
        (problem) =>
          setUploads((list) => list.map((upload) => (upload.key === key ? { key, name: file.name, size: file.size, state: 'failed', message: problemText(problem) } : upload))),
      )
    }
  }

  return {
    files,
    setFiles,
    uploading,
    attachment: {
      prompt: ct('composer.files.prompt'),
      browseLabel: ct('composer.files.browse'),
      hint: ct('composer.files.hint'),
      accept: AttachmentLimits.Accept,
      error: fileError ?? typesError ?? undefined,
      disabled: files.length >= MAX_FILES_PER_MESSAGE,
      onFiles: addFiles,
      children: (
        <>
          {types === null && !typesError ? <LoadOnMount load={loadTypes} /> : null}
          {usableTypes.length > 0 ? (
            <SelectField
              label={ct('composer.files.type')}
              value={typeId}
              onChange={setTypeId}
              placeholder={ct('composer.files.chooseType')}
              options={usableTypes.map((type) => ({ value: String(type.id), label: type.name }))}
            />
          ) : null}
        </>
      ),
      attached:
        files.length > 0 || uploads.length > 0 ? (
          <div className="comm-message__files">
            {files.map((file) => (
              <AttachmentChip
                key={file.id}
                fileName={file.fileName}
                documentType={file.documentType}
                sizeBytes={file.sizeBytes}
                onRemove={() => setFiles((list) => list.filter((item) => item.id !== file.id))}
              />
            ))}
            {uploads.map((upload) => (
              <AttachmentChip
                key={upload.key}
                fileName={upload.name}
                documentType=""
                sizeBytes={upload.size}
                status={upload.state === 'uploading' ? ct('composer.files.uploading') : ct('composer.files.failed', { message: upload.message })}
                onRemove={upload.state === 'failed' ? () => setUploads((list) => list.filter((item) => item.key !== upload.key)) : undefined}
              />
            ))}
          </div>
        ) : null,
    },
  }
}
