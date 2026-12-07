import { useCallback, useEffect, useRef, useState } from 'react'
import { t } from '../../../../i18n/i18n.ts'
import { ApiProblem, type MedicalRequestServices } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import {
  AttachmentLimits,
  OTHER_DOCUMENT_TYPE,
  type AttachmentChange,
  type AttachmentView,
  type DocumentTypeOption,
  type Readiness,
  type RequiredDocuments,
} from '../../types/medicalRequest.ts'
import { checkFile, uploadErrorText } from '../steps/ReviewAttachStep/reviewAttachSchema.ts'
import type { DraftIdentity } from './formModel.ts'

/** A file that isn't an attachment (yet): uploading, or refused by the browser's checks or the API. */
export type PendingFile = {
  localId: string
  fileName: string
  /** The browser's idea of the type, for the row's icon only. */
  contentType: string
} & ({ state: 'uploading' } | { state: 'failed'; error: string })

/**
 * A saved attachment's row while it is being changed or removed, or why that failed. `requested` is the change being
 * saved: the row shows it at once (and goes back if the save fails).
 */
export type AttachmentRowState = { busy: boolean; error: string | null; requested?: AttachmentChange }

/**
 * Step 4's data, shared by the step and its rail panel: the document types, the draft's attachments, the files being
 * uploaded or refused, the required documents and the readiness. Files are saved as they are added (they don't use or
 * change the request's version, section 13.7); the required documents and the readiness are asked again after every
 * change of a file and every save of the draft.
 */
export type ReviewAttachData = {
  /** Starts loading; Step 4 and its panel call it when they open (nothing is fetched on Steps 1–3). */
  open: () => void
  documentTypes: DocumentTypeOption[]
  attachments: AttachmentView[]
  /** True until the list has loaded once for this draft. */
  loadingAttachments: boolean
  attachmentsError: string | null
  pending: PendingFile[]
  rowStates: Partial<Record<number, AttachmentRowState>>
  /** The last known required documents (null until loaded). */
  required: RequiredDocuments | null
  /** The last known readiness (null until loaded or when it failed). */
  readiness: Readiness | null
  /** True while the required documents and readiness are being asked again. */
  checking: boolean
  checkError: string | null
  /** True while any file uploads: the wizard waits before moving on. */
  uploading: boolean
  /** Checks the files in the browser, then uploads the accepted ones one by one with a preselected document type. */
  upload: (files: File[]) => Promise<void>
  dismissPending: (localId: string) => void
  change: (attachment: AttachmentView, change: AttachmentChange) => Promise<void>
  /** Resolves true when the file was removed. */
  remove: (attachment: AttachmentView) => Promise<boolean>
  /** The readiness from a review save's answer (also a 400's), shown until the next check. */
  setReadiness: (readiness: Readiness) => void
  /** Loads the list again (e.g. after the draft was reloaded). */
  reload: () => void
  /** Asks for the required documents and readiness again (after a failed check). */
  recheck: () => void
}

type LoadedList = { key: string; items: AttachmentView[]; error: string | null }
type LoadedChecks = { key: string; required: RequiredDocuments | null; readiness: Readiness | null; error: string | null }

let localIds = 0

/** The type a new file gets: the first required type that nothing included covers yet, otherwise "Other". */
function preselect(
  types: readonly DocumentTypeOption[],
  required: RequiredDocuments | null,
  taken: ReadonlySet<number>,
): number | null {
  const missing = (required?.required ?? []).map((r) => r.documentType.id).find((id) => !taken.has(id) && types.some((t) => t.id === id))
  return missing ?? types.find((t) => t.code === OTHER_DOCUMENT_TYPE)?.id ?? types[0]?.id ?? null
}

export function useReviewAttachData(services: MedicalRequestServices, draft: DraftIdentity | null): ReviewAttachData {
  const [requested, setRequested] = useState(false)
  const [documentTypes, setDocumentTypes] = useState<DocumentTypeOption[]>([])
  const [listReload, setListReload] = useState(0)
  const [list, setList] = useState<LoadedList | null>(null)
  const [revision, setRevision] = useState(0)
  const [checks, setChecks] = useState<LoadedChecks | null>(null)
  const [pending, setPending] = useState<PendingFile[]>([])
  const [rowStates, setRowStates] = useState<Partial<Record<number, AttachmentRowState>>>({})

  const draftId = draft?.id ?? null
  const version = draft?.version ?? null
  const listKey = requested && draftId !== null ? `${draftId}:${listReload}` : null
  const checkKey = requested && draftId !== null ? `${draftId}:${version}:${revision}` : null

  // The document types, once.
  useEffect(() => {
    if (!requested) {
      return
    }
    const controller = new AbortController()
    services.lookups.documentTypes(controller.signal).then(setDocumentTypes, () => {
      // Without types no file can be uploaded; each refused upload says why.
    })
    return () => controller.abort()
  }, [services, requested])

  // The attachments, for this draft (and again on reload).
  useEffect(() => {
    if (listKey === null || draftId === null) {
      return
    }
    const controller = new AbortController()
    services.attachments.list(draftId, controller.signal).then(
      (items) => setList({ key: listKey, items, error: null }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setList((previous) => ({ key: listKey, items: previous?.items ?? [], error: describeProblem(error) }))
        }
      },
    )
    return () => controller.abort()
  }, [services, listKey, draftId])

  // The required documents and readiness, after every saved change.
  useEffect(() => {
    if (checkKey === null || draftId === null) {
      return
    }
    const controller = new AbortController()
    Promise.all([services.attachments.requiredDocuments(draftId, controller.signal), services.drafts.readiness(draftId, controller.signal)]).then(
      ([required, readiness]) => setChecks({ key: checkKey, required, readiness, error: null }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setChecks((previous) => ({ key: checkKey, required: previous?.required ?? null, readiness: null, error: describeProblem(error) }))
        }
      },
    )
    return () => controller.abort()
  }, [services, checkKey, draftId])

  const attachments = list?.items ?? []
  const required = checks?.required ?? null

  // The latest values, for uploads that finish after later renders.
  const latest = useRef({ attachments, pending, required, documentTypes })
  useEffect(() => {
    latest.current = { attachments, pending, required, documentTypes }
  })

  // Stable, so the step and panel can call it from an effect.
  const open = useCallback(() => setRequested(true), [])

  const setRow = (id: number, state: AttachmentRowState | undefined) => setRowStates((previous) => ({ ...previous, [id]: state }))

  const upload = async (files: File[]) => {
    if (draftId === null) {
      return
    }
    const id = draftId
    const current = latest.current
    const uploadingNow = current.pending.filter((p) => p.state === 'uploading').length
    let room = AttachmentLimits.MaxFiles - current.attachments.length - uploadingNow
    const taken = new Set(current.attachments.filter((a) => a.includeInRequest).map((a) => a.documentType.id))
    const queue: { localId: string; file: File; documentTypeId: number | null }[] = []

    const rows = files.map((file): PendingFile => {
      const localId = `upload-${++localIds}`
      const base = { localId, fileName: file.name, contentType: file.type }
      const problem = checkFile(file) ?? (room <= 0 ? 'too-many-files' : null)
      if (problem) {
        return { ...base, state: 'failed', error: uploadErrorText(problem) }
      }
      room -= 1
      const documentTypeId = preselect(current.documentTypes, current.required, taken)
      if (documentTypeId !== null) {
        taken.add(documentTypeId)
      }
      queue.push({ localId, file, documentTypeId })
      return { ...base, state: 'uploading' }
    })
    setPending((previous) => [...previous, ...rows])

    const fail = (localId: string, error: string) =>
      setPending((previous) => previous.map((p) => (p.localId === localId ? { ...p, state: 'failed', error } : p)))

    for (const item of queue) {
      if (item.documentTypeId === null) {
        fail(item.localId, t('medicalRequests.create.reviewAttach.errors.noDocumentTypes'))
        continue
      }
      try {
        const saved = await services.attachments.upload(id, item.file, item.documentTypeId, true)
        setList((previous) => (previous ? { ...previous, items: [...previous.items, saved] } : previous))
        setPending((previous) => previous.filter((p) => p.localId !== item.localId))
        setRevision((r) => r + 1)
      } catch (error) {
        fail(item.localId, uploadErrorText(error))
      }
    }
  }

  const change = async (attachment: AttachmentView, patch: AttachmentChange) => {
    if (draftId === null) {
      return
    }
    setRow(attachment.id, { busy: true, error: null, requested: patch })
    try {
      const saved = await services.attachments.update(draftId, attachment.id, patch, attachment.version)
      setList((previous) => (previous ? { ...previous, items: previous.items.map((a) => (a.id === saved.id ? saved : a)) } : previous))
      setRow(attachment.id, undefined)
      setRevision((r) => r + 1)
    } catch (error) {
      if (error instanceof ApiProblem && error.kind === 'conflict' && error.conflictCode === 'stale-version') {
        // Changed elsewhere (another tab): show the file as it is now.
        setListReload((n) => n + 1)
        setRevision((r) => r + 1)
        setRow(attachment.id, { busy: false, error: t('medicalRequests.create.reviewAttach.errors.changedElsewhere') })
      } else {
        setRow(attachment.id, { busy: false, error: uploadErrorText(error) })
      }
    }
  }

  const remove = async (attachment: AttachmentView): Promise<boolean> => {
    if (draftId === null) {
      return false
    }
    setRow(attachment.id, { busy: true, error: null })
    try {
      await services.attachments.remove(draftId, attachment.id)
      setList((previous) => (previous ? { ...previous, items: previous.items.filter((a) => a.id !== attachment.id) } : previous))
      setRow(attachment.id, undefined)
      setRevision((r) => r + 1)
      return true
    } catch (error) {
      setRow(attachment.id, { busy: false, error: uploadErrorText(error) })
      return false
    }
  }

  return {
    open,
    documentTypes,
    attachments,
    loadingAttachments: listKey !== null && (list === null || (list.key !== listKey && list.items.length === 0)),
    attachmentsError: list?.key === listKey ? (list?.error ?? null) : null,
    pending,
    rowStates,
    required,
    readiness: checks?.readiness ?? null,
    checking: checkKey !== null && checks?.key !== checkKey,
    checkError: checks?.key === checkKey ? (checks?.error ?? null) : null,
    uploading: pending.some((p) => p.state === 'uploading'),
    upload,
    dismissPending: (localId) => setPending((previous) => previous.filter((p) => p.localId !== localId)),
    change,
    remove,
    setReadiness: (readiness) => setChecks((previous) => (previous ? { ...previous, readiness, error: null } : previous)),
    reload: () => {
      setListReload((n) => n + 1)
      setRowStates({})
    },
    recheck: () => setRevision((r) => r + 1),
  }
}
