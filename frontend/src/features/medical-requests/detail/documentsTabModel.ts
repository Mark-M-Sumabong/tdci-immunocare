import type { DocumentRequirement, DocumentsTabSection, DocumentsTabSectionData, DocumentsTabSectionType } from '../types/requestDetail.ts'
import type { FileDialogMode } from './DocumentFileDialog.tsx'

// Shared by the Documents tab and the Edit page's Updated Documents.

/** The section of a type, when it was built; `null` when absent or failed (the failed one shows its own message). */
export function sectionOf<T extends DocumentsTabSectionType>(sections: DocumentsTabSection[], type: T): DocumentsTabSectionData[T] | null {
  const section = sections.find((s) => s.type === type)
  return section && !section.error ? (section.data as DocumentsTabSectionData[T]) : null
}

/** What the upload dialog offers: the requirements the viewer may upload for and, when allowed, the stage's other types. */
export function uploadMode(requirements: readonly DocumentRequirement[], stageUpload: boolean, preferredTypeId?: number): FileDialogMode {
  return {
    kind: 'upload',
    requirements: requirements
      .filter((r) => r.allowedActions.includes('upload'))
      // Missing means needed and not met: an Optional or not-applying requirement is never "missing".
      .map((r) => ({
        documentTypeId: r.documentTypeId,
        documentType: r.documentType,
        missing: !r.met && r.level !== 'Optional' && r.applicability === 'Applies',
      })),
    stageUpload,
    preferredTypeId,
  }
}
