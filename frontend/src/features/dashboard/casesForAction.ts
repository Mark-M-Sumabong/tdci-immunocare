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

/** The most urgent open cases (the table rows) and how many are open in total (the badge). */
export type CasesForAction = {
  totalCount: number
  items: ActiveCase[]
}
