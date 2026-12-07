/**
 * Features that are built behind a switch. Change a value here and rebuild; there is no runtime toggle.
 */
export const features = {
  /** The detail page's "Download Summary (PDF)" button. Off until a PDF library is approved (TODO(pdf)). */
  requestSummaryPdf: false,
} as const
