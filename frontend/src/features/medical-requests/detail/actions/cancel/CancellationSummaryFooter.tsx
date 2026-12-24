import { Download, Printer, RotateCcw } from 'lucide-react'
import { printToPdf } from '../../footerPdf.ts'
import { at } from '../actionText.ts'

/** Reopen Request (when allowed), Download Cancellation Summary (PDF) and Print. */
export function CancellationSummaryFooter({ onReopen }: { onReopen?: () => void }) {
  return (
    <div className="request-detail__footer-actions">
      {onReopen ? (
        <button type="button" className="button" onClick={onReopen}>
          <RotateCcw size={16} aria-hidden="true" />
          {at('reopen.button')}
        </button>
      ) : null}
      {/* TODO(pdf): a server-side Cancellation Summary replaces printing once approved (decision 17). */}
      <button type="button" className="button" onClick={printToPdf} title={at('cancel.footer.downloadHint')} aria-describedby="cancel-pdf-hint">
        <Download size={16} aria-hidden="true" />
        {at('cancel.footer.download')}
      </button>
      <span id="cancel-pdf-hint" className="visually-hidden">
        {at('cancel.footer.downloadHint')}
      </span>
      <button type="button" className="button button--primary" onClick={() => window.print()}>
        <Printer size={16} aria-hidden="true" />
        {at('cancel.footer.print')}
      </button>
    </div>
  )
}
