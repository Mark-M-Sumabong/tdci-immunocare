export type RequestTypeCount = {
  key: string
  label: string
  /** Number of medical requests of this type in the selected period. */
  count: number
}

/**
 * Sample counts matching the mockup's shares (42.3%, 23.5%, 15.8%, 11.2%, 7.2%).
 * Module 7 will load these from the API. Most frequent first; the last entry groups the rest.
 */
export const sampleRequestTypeCounts: RequestTypeCount[] = [
  { key: 'peme', label: 'PEME (Pre-Employment)', count: 423 },
  { key: 'fit-to-work', label: 'Fit-to-Work Clearance', count: 235 },
  { key: 'periodic', label: 'Periodic Medical', count: 158 },
  { key: 'special', label: 'Special Exam / Diagnostics', count: 112 },
  { key: 'others', label: 'Others', count: 72 },
]
