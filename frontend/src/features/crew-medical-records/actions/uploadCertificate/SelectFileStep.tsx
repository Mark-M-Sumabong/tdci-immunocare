import { CheckCircle2 } from 'lucide-react'
import { FileDropZone } from '../../../../components/files/FileDropZone.tsx'
import { FileList, FileRow } from '../../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../../components/files/fileSize.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { ACCEPTED_FILES } from '../../create/steps/CertificateForm.tsx'
import { ct } from '../../create/wizardText.ts'
import { ut } from './uploadForm.ts'

/** A file chosen in this visit, whose first bytes were checked. The address shows it straight from this computer. */
export type PickedFile = { file: File; format: string; url: string }
/** The file as the draft has it. */
export type StoredFile = { fileName: string; contentType: string; sizeBytes: number }

type SelectFileStepProps = {
  picked: PickedFile | null
  stored: StoredFile | null
  checking: boolean
  disabled: boolean
  error?: string
  onFile: (file: File) => void
}

export function SelectFileStep({ picked, stored, checking, disabled, error, onFile }: SelectFileStepProps) {
  return (
    <StepSection title={ut('steps.file')} description={ut('fileHint')}>
      <FileDropZone
        prompt={ct('files.promptOne')}
        browseLabel={picked || stored ? ut('replaceFile') : ct('files.browse')}
        hint={ut('accepted')}
        accept={ACCEPTED_FILES}
        multiple={false}
        disabled={disabled || checking}
        error={error}
        onFiles={([file]) => onFile(file)}
      />
      <div role="status">
        {checking ? (
          <p>{ut('checkingFile')}</p>
        ) : picked ? (
          <p className="upload-certificate__status">
            <CheckCircle2 size={18} aria-hidden="true" />
            {ut('ready', { type: picked.format, size: formatFileSize(picked.file.size) })}
          </p>
        ) : null}
      </div>
      {picked || stored ? <UploadedFile picked={picked} stored={stored} savedAt={null} /> : null}
    </StepSection>
  )
}

const uploadTime = new Intl.DateTimeFormat('en', { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })

/** The file's name and size, and when it was uploaded once it is. */
export function UploadedFile({ picked, stored, savedAt }: { picked: PickedFile | null; stored: StoredFile | null; savedAt: Date | null }) {
  const [name, type, size] = picked ? [picked.file.name, picked.file.type, picked.file.size] : [stored?.fileName ?? '', stored?.contentType ?? '', stored?.sizeBytes ?? 0]
  const when = !stored || (picked && !savedAt) ? null : savedAt ? ut('stored', { time: uploadTime.format(savedAt) }) : ut('storedBefore')
  return (
    <FileList label={ut('preview')}>
      <FileRow fileName={name} contentType={type} meta={[formatFileSize(size), when].filter(Boolean).join(' · ')} />
    </FileList>
  )
}
