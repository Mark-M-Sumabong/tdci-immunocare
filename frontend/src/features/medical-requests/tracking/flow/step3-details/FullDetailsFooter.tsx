import { ArrowLeft, ArrowRight, Download, Link2, Printer } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { dt } from '../../../detail/detailText.ts'
import { printToPdf } from '../../../detail/footerPdf.ts'
import type { TrackingTab } from '../../types.ts'
import { ft } from '../flowText.ts'

/** How long the "Copied" confirmation stays. */
const CONFIRMATION_MS = 4000

/** Back, Share, Download Report, Print and on to Related Actions. The report is what is on screen, through the print dialog (decision 6). */
export function FullDetailsFooter({ id, tab }: { id: number; tab: TrackingTab }) {
  const [shared, setShared] = useState<'copied' | 'copyFailed' | null>(null)
  const timer = useRef<number | undefined>(undefined)
  useEffect(() => () => window.clearTimeout(timer.current), [])

  const share = async () => {
    window.clearTimeout(timer.current)
    try {
      await navigator.clipboard.writeText(`${window.location.origin}${appPaths.trackRequest(id, 'details', tab)}`)
      setShared('copied')
    } catch {
      setShared('copyFailed')
    }
    timer.current = window.setTimeout(() => setShared(null), CONFIRMATION_MS)
  }

  return (
    <footer className="request-detail__footer print-hidden">
      <button type="button" className="button" onClick={() => navigate(appPaths.trackRequest(id))}>
        <ArrowLeft size={16} aria-hidden="true" />
        {ft('details.back')}
      </button>
      <div className="request-detail__footer-actions">
        <span className="track__shared" role="status">
          {shared ? ft(`details.${shared}`) : ''}
        </span>
        <button type="button" className="button" onClick={() => void share()} title={ft('details.shareHint')}>
          <Link2 size={16} aria-hidden="true" />
          {ft('details.share')}
        </button>
        <button type="button" className="button" onClick={printToPdf} title={dt('footer.downloadSummaryHint')}>
          <Download size={16} aria-hidden="true" />
          {ft('details.download')}
        </button>
        <button type="button" className="button" onClick={() => window.print()}>
          <Printer size={16} aria-hidden="true" />
          {dt('footer.print')}
        </button>
        <button type="button" className="button button--primary" onClick={() => navigate(appPaths.trackRequest(id, 'actions'))}>
          {ft('steps.actions')}
          <ArrowRight size={16} aria-hidden="true" />
        </button>
      </div>
    </footer>
  )
}
