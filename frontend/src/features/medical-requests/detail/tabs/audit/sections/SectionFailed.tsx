import { SectionFailed as SharedSectionFailed } from '../../../../../../components/feedback/SectionFailed.tsx'
import { auditText } from '../auditText.ts'

/** A section that couldn't be loaded, with this tab's text and a retry (components/feedback/SectionFailed). */
export function SectionFailed({ message, onRetry }: { message?: string; onRetry?: () => void }) {
  return (
    <div className="audit-tab__failed">
      <SharedSectionFailed message={message ?? auditText('sectionFailed')} />
      {onRetry ? (
        <button type="button" className="button button--small" onClick={onRetry}>
          {auditText('retry')}
        </button>
      ) : null}
    </div>
  )
}
