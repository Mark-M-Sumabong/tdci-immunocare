import { useEffect, useId, useRef, useState } from 'react'
import { CircleCheck, CircleDashed, Eye, Trash2, X } from 'lucide-react'
import { Dialog } from '../../../../../components/Dialog.tsx'
import { FileDropZone } from '../../../../../components/files/FileDropZone.tsx'
import { FileList, FileRow, type FileRowStatus } from '../../../../../components/files/FileList.tsx'
import { FilePreviewDialog, type FilePreviewState } from '../../../../../components/files/FilePreviewDialog.tsx'
import { formatFileSize } from '../../../../../components/files/fileSize.ts'
import { t } from '../../../../../i18n/i18n.ts'
import { AttachmentLimits, type AttachmentView, type ContentDisposition } from '../../../types/medicalRequest.ts'
import { useMedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import { uploadErrorText } from './reviewAttachSchema.ts'

const uploadedFormat = new Intl.DateTimeFormat('en', { month: 'short', day: 'numeric', year: 'numeric' })

/** "Dec 7, 2026" in the browser's time zone; the raw value when it isn't a date. */
function formatUploaded(instant: string): string {
  const parsed = new Date(instant)
  return Number.isNaN(parsed.getTime()) ? instant : uploadedFormat.format(parsed)
}

type Preview = { attachment: AttachmentView; state: FilePreviewState }

/**
 * "Attach Documents": the required documents, the drop zone and the files. Each file is uploaded as soon as it is
 * added, with a document type preselected (the first required type still missing, otherwise Other); its type and
 * "Include in request" are changed in place. View shows the file in a dialog; every view and download is recorded by
 * the API. Nothing here is saved by Save as Draft: files are saved as they change.
 */
export function AttachDocuments({ disabled }: { disabled: boolean }) {
  const { reviewAttach, draft, services } = useMedicalRequestForm()
  const { attachments, pending, rowStates, required, documentTypes } = reviewAttach
  const headingId = useId()
  const [preview, setPreview] = useState<Preview | null>(null)
  const [confirmRemove, setConfirmRemove] = useState<AttachmentView | null>(null)
  const [downloadError, setDownloadError] = useState<string | null>(null)

  // The preview's object URL and request: revoked and aborted when it closes or the step unmounts.
  const previewUrl = useRef<string | null>(null)
  const previewRequest = useRef<AbortController | null>(null)
  const releasePreview = () => {
    previewRequest.current?.abort()
    previewRequest.current = null
    if (previewUrl.current) {
      URL.revokeObjectURL(previewUrl.current)
      previewUrl.current = null
    }
  }
  useEffect(
    () => () => {
      previewRequest.current?.abort()
      if (previewUrl.current) {
        URL.revokeObjectURL(previewUrl.current)
      }
    },
    [],
  )

  const fetchFile = async (attachment: AttachmentView, disposition: ContentDisposition, signal?: AbortSignal): Promise<Blob> => {
    if (!draft) {
      throw new Error('The draft is not saved.')
    }
    const blob = await services.attachments.content(draft.id, attachment.id, disposition, signal)
    // Typed as the API detected it, so the browser shows a PDF as a PDF whatever the response said.
    return new Blob([blob], { type: attachment.contentType })
  }

  const openPreview = (attachment: AttachmentView) => {
    releasePreview()
    const controller = new AbortController()
    previewRequest.current = controller
    setPreview({ attachment, state: { kind: 'loading' } })
    fetchFile(attachment, 'inline', controller.signal).then(
      (blob) => {
        if (controller.signal.aborted) {
          return
        }
        previewUrl.current = URL.createObjectURL(blob)
        setPreview({ attachment, state: { kind: 'ready', url: previewUrl.current } })
      },
      () => {
        if (!controller.signal.aborted) {
          setPreview({ attachment, state: { kind: 'error' } })
        }
      },
    )
  }

  const closePreview = () => {
    releasePreview()
    setPreview(null)
  }

  const download = async (attachment: AttachmentView) => {
    setDownloadError(null)
    try {
      // Fetched again as a download, so the access log records a download, not a view.
      const url = URL.createObjectURL(await fetchFile(attachment, 'attachment'))
      const link = document.createElement('a')
      link.href = url
      link.download = attachment.fileName
      link.click()
      // Give the browser a moment to start the download before the URL goes.
      window.setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (error) {
      setDownloadError(t('medicalRequests.create.reviewAttach.files.downloadFailed', { message: uploadErrorText(error) }))
    }
  }

  const remove = async (attachment: AttachmentView) => {
    setConfirmRemove(null)
    await reviewAttach.remove(attachment)
  }

  const full = attachments.length + pending.filter((p) => p.state === 'uploading').length >= AttachmentLimits.MaxFiles
  const typeOptions = (attachment: AttachmentView) =>
    documentTypes.some((type) => type.id === attachment.documentType.id) ? documentTypes : [...documentTypes, attachment.documentType]

  return (
    <section className="review-attach__section" aria-labelledby={headingId}>
      <h3 id={headingId} className="review-attach__heading">
        {t('medicalRequests.create.reviewAttach.files.title')}
      </h3>

      <div className="required-documents" aria-live="polite">
        {required === null ? (
          <p className="required-documents__summary">{t('medicalRequests.create.reviewAttach.required.loading')}</p>
        ) : required.requiredCount === 0 ? (
          <p className="required-documents__summary">{t('medicalRequests.create.reviewAttach.required.none')}</p>
        ) : (
          <>
            <p className="required-documents__summary">
              {t('medicalRequests.create.reviewAttach.required.count', { attached: required.attachedCount, required: required.requiredCount })}
            </p>
            <ul className="required-documents__list">
              {required.required.map(({ documentType, attached }) => (
                <li key={documentType.id} className={`required-documents__item${attached ? ' required-documents__item--attached' : ''}`}>
                  {attached ? <CircleCheck size={14} aria-hidden="true" /> : <CircleDashed size={14} aria-hidden="true" />}
                  {documentType.name}
                  <span className="visually-hidden">
                    {' '}
                    ({attached ? t('medicalRequests.create.reviewAttach.required.attached') : t('medicalRequests.create.reviewAttach.required.missing')})
                  </span>
                </li>
              ))}
            </ul>
          </>
        )}
      </div>

      <FileDropZone
        prompt={t('medicalRequests.create.reviewAttach.files.prompt')}
        browseLabel={t('medicalRequests.create.reviewAttach.files.browse')}
        hint={
          full
            ? t('medicalRequests.create.reviewAttach.files.full', { max: AttachmentLimits.MaxFiles })
            : t('medicalRequests.create.reviewAttach.files.hint', { max: AttachmentLimits.MaxFiles })
        }
        accept={AttachmentLimits.Accept}
        disabled={disabled || draft === null || full}
        onFiles={(files) => void reviewAttach.upload(files)}
      />

      {reviewAttach.attachmentsError ? (
        <p className="review-attach__problem" role="alert">
          {t('medicalRequests.create.reviewAttach.files.loadFailed', { message: reviewAttach.attachmentsError })}
        </p>
      ) : null}
      {downloadError ? (
        <p className="review-attach__problem" role="alert">
          {downloadError}
        </p>
      ) : null}

      {reviewAttach.loadingAttachments ? (
        <p className="review-attach__empty">{t('medicalRequests.create.reviewAttach.files.loading')}</p>
      ) : attachments.length === 0 && pending.length === 0 ? (
        <p className="review-attach__empty">{t('medicalRequests.create.reviewAttach.files.empty')}</p>
      ) : (
        <FileList label={t('medicalRequests.create.reviewAttach.files.listLabel')} className="review-attach__files">
          {attachments.map((attachment) => {
            const state = rowStates[attachment.id]
            const status: FileRowStatus | undefined = state?.busy
              ? { kind: 'uploading', text: t('medicalRequests.create.reviewAttach.files.saving') }
              : state?.error
                ? { kind: 'error', text: state.error }
                : undefined
            const name = attachment.fileName
            const rowDisabled = disabled || state?.busy === true
            // While a change saves, the row shows it already.
            const includeInRequest = state?.requested?.includeInRequest ?? attachment.includeInRequest
            const documentTypeId = state?.requested?.documentTypeId ?? attachment.documentType.id
            return (
              <FileRow
                key={attachment.id}
                fileName={name}
                contentType={attachment.contentType}
                meta={t('medicalRequests.create.reviewAttach.files.meta', {
                  size: formatFileSize(attachment.sizeBytes),
                  date: formatUploaded(attachment.uploadedAt),
                })}
                status={status}
                include={{
                  checked: includeInRequest,
                  onChange: (checked) => void reviewAttach.change(attachment, { includeInRequest: checked }),
                  label: t('medicalRequests.create.reviewAttach.files.include', { name }),
                  disabled: rowDisabled,
                }}
                control={
                  <select
                    className="field__control review-attach__type"
                    value={documentTypeId}
                    disabled={rowDisabled}
                    aria-label={t('medicalRequests.create.reviewAttach.files.documentType', { name })}
                    onChange={(event) => void reviewAttach.change(attachment, { documentTypeId: Number(event.target.value) })}
                  >
                    {typeOptions(attachment).map((type) => (
                      <option key={type.id} value={type.id}>
                        {type.name}
                      </option>
                    ))}
                  </select>
                }
                actions={
                  <>
                    <button
                      type="button"
                      className="review-attach__icon-button"
                      onClick={() => openPreview(attachment)}
                      disabled={state?.busy === true}
                      aria-label={t('medicalRequests.create.reviewAttach.files.view', { name })}
                      title={t('medicalRequests.create.reviewAttach.files.viewShort')}
                    >
                      <Eye size={16} aria-hidden="true" />
                    </button>
                    <button
                      type="button"
                      className="review-attach__icon-button review-attach__icon-button--danger"
                      onClick={() => setConfirmRemove(attachment)}
                      disabled={rowDisabled}
                      aria-label={t('medicalRequests.create.reviewAttach.files.remove', { name })}
                      title={t('medicalRequests.create.reviewAttach.files.removeShort')}
                    >
                      <Trash2 size={16} aria-hidden="true" />
                    </button>
                  </>
                }
              />
            )
          })}
          {pending.map((file) => (
            <FileRow
              key={file.localId}
              fileName={file.fileName}
              contentType={file.contentType}
              status={
                file.state === 'uploading'
                  ? { kind: 'uploading', text: t('medicalRequests.create.reviewAttach.files.uploading') }
                  : { kind: 'error', text: file.error }
              }
              actions={
                file.state === 'failed' ? (
                  <button
                    type="button"
                    className="review-attach__icon-button"
                    onClick={() => reviewAttach.dismissPending(file.localId)}
                    aria-label={t('medicalRequests.create.reviewAttach.files.dismiss', { name: file.fileName })}
                    title={t('medicalRequests.create.actions.dismiss')}
                  >
                    <X size={16} aria-hidden="true" />
                  </button>
                ) : undefined
              }
            />
          ))}
        </FileList>
      )}

      {preview ? (
        <FilePreviewDialog
          title={preview.attachment.fileName}
          contentType={preview.attachment.contentType}
          state={preview.state}
          texts={{
            loading: t('medicalRequests.create.reviewAttach.preview.loading'),
            failed: t('medicalRequests.create.reviewAttach.preview.failed'),
            frameTitle: t('medicalRequests.create.reviewAttach.preview.of', { name: preview.attachment.fileName }),
            imageAlt: t('medicalRequests.create.reviewAttach.preview.of', { name: preview.attachment.fileName }),
            unsupported: t('medicalRequests.create.reviewAttach.preview.unsupported'),
            download: t('medicalRequests.create.reviewAttach.preview.download'),
            close: t('medicalRequests.create.reviewAttach.preview.close'),
          }}
          onDownload={() => void download(preview.attachment)}
          onClose={closePreview}
        />
      ) : null}

      {confirmRemove ? (
        <Dialog
          title={t('medicalRequests.create.reviewAttach.removeDialog.title', { name: confirmRemove.fileName })}
          onClose={() => setConfirmRemove(null)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setConfirmRemove(null)}>
                {t('medicalRequests.create.reviewAttach.removeDialog.keep')}
              </button>
              <button type="button" className="button button--danger" onClick={() => void remove(confirmRemove)}>
                {t('medicalRequests.create.reviewAttach.removeDialog.remove')}
              </button>
            </>
          }
        >
          <p>{t('medicalRequests.create.reviewAttach.removeDialog.body')}</p>
        </Dialog>
      ) : null}
    </section>
  )
}
