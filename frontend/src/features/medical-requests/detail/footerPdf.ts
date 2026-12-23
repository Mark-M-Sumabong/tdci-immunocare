import type { RequestTabId } from '../types/requestDetail.ts'

/**
 * The footer's PDF button on one tab (change C4, medical-request-process-tracking.md): its label and hint (keys under
 * `medicalRequests.detail.*`) and what it does. Tabs without an entry have no PDF button; Print is always there.
 */
export type FooterPdfButton = {
  label: string
  hint: string
  run: () => void
}

/** The browser's print dialog, where Save as PDF is chosen. A server-side PDF stays postponed (decision 6, D7). */
export function printToPdf(): void {
  window.print()
}

/**
 * The tabs with a PDF button. Request Details is the request's summary (Q7, medical-request-details-tab.md); its label
 * and hint are unchanged.
 */
export const FOOTER_PDF_BUTTONS: Partial<Record<RequestTabId, FooterPdfButton>> = {
  'request-details': { label: 'footer.downloadSummary', hint: 'footer.downloadSummaryHint', run: printToPdf },
  // TODO(pdf): a server-side Process Report replaces printing once approved (D7).
  'process-tracking': {
    label: 'processTracking.footer.downloadReport',
    hint: 'processTracking.footer.downloadReportHint',
    run: printToPdf,
  },
  // TODO(pdf): a server-side SLA Report replaces printing once approved (S10). Section B is printed only when sent.
  sla: { label: 'sla.footer.downloadReport', hint: 'sla.footer.downloadReportHint', run: printToPdf },
  // TODO(pdf): a server-side Cost Report replaces printing once approved (C11). The tab exists only with ViewCost.
  'cost-coverage': { label: 'cost.footer.downloadReport', hint: 'cost.footer.downloadReportHint', run: printToPdf },
  // TODO(pdf): a server-side Audit Trail report (`GET /{id}/audit-report.pdf`) replaces printing once approved (A7).
  'audit-trail': { label: 'audit.footer.downloadReport', hint: 'audit.footer.downloadReportHint', run: printToPdf },
  // TODO(pdf): a server-side Communication Log replaces printing once approved. Only what the viewer sees is printed.
  notes: { label: 'communication.footer.downloadLog', hint: 'communication.footer.downloadLogHint', run: printToPdf },
}
