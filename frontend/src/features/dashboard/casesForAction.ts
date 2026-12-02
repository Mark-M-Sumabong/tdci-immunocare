export type CaseStatus = 'pending-results' | 'for-renewal' | 'in-process' | 'for-review'

export type ActiveCase = {
  id: string
  crew: { familyName: string; givenName: string }
  /** What is missing or needs doing, e.g. "Expired Medical Certificate". */
  requirement: string
  status: CaseStatus
  /** ISO date "YYYY-MM-DD". */
  dueDate: string
}

/**
 * Sample cases from the dashboard mockup: the most urgent "For Action" cases, earliest due first.
 * Module 7 will load these from the API.
 */
export const sampleActiveCases: ActiveCase[] = [
  {
    id: 'c1',
    crew: { familyName: 'Dela Cruz', givenName: 'Mark' },
    requirement: 'PEME – Incomplete Tests',
    status: 'pending-results',
    dueDate: '2026-06-28',
  },
  {
    id: 'c2',
    crew: { familyName: 'Santos', givenName: 'Miron' },
    requirement: 'Expired Medical Certificate',
    status: 'for-renewal',
    dueDate: '2026-06-30',
  },
  {
    id: 'c3',
    crew: { familyName: 'Reyes', givenName: 'Alvin' },
    requirement: 'Additional Diagnostics (CXR)',
    status: 'in-process',
    dueDate: '2026-07-02',
  },
  {
    id: 'c4',
    crew: { familyName: 'Villanueva', givenName: 'Carlo' },
    requirement: 'Fit-to-Work Clearance',
    status: 'for-review',
    dueDate: '2026-07-05',
  },
]
