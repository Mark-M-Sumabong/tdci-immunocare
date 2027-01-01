import { CalendarPlus, FileSpreadsheet, FileText, Printer, Share2 } from 'lucide-react'
import { ct } from './complianceText.ts'

type ReportActionsProps = {
  rights: { exportCompliance: boolean; scheduleReview: boolean }
  /** A file is being made. */
  busy: boolean
  /** Nothing to print or save yet. */
  disabled: boolean
  onExport: (kind: 'pdf' | 'csv') => void
  onPrint: () => void
  onShare: () => void
  onSchedule: () => void
}

export function ReportActions({ rights, busy, disabled, onExport, onPrint, onShare, onSchedule }: ReportActionsProps) {
  return (
    <>
      {rights.exportCompliance ? (
        <>
          <button type="button" className="button" disabled={busy || disabled} onClick={() => onExport('pdf')}>
            <FileText size={16} aria-hidden="true" />
            {ct('actions.pdf')}
          </button>
          <button type="button" className="button" disabled={busy || disabled} onClick={() => onExport('csv')}>
            <FileSpreadsheet size={16} aria-hidden="true" />
            {ct('actions.csv')}
          </button>
        </>
      ) : null}
      <button type="button" className="button" disabled={disabled} onClick={onPrint}>
        <Printer size={16} aria-hidden="true" />
        {ct('actions.print')}
      </button>
      <button type="button" className="button" onClick={onShare}>
        <Share2 size={16} aria-hidden="true" />
        {ct('actions.share')}
      </button>
      {rights.scheduleReview ? (
        <button type="button" className="button button--primary" onClick={onSchedule}>
          <CalendarPlus size={16} aria-hidden="true" />
          {ct('actions.schedule')}
        </button>
      ) : null}
    </>
  )
}
