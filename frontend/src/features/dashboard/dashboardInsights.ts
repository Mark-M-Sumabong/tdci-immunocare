/** How an insight is shown: decides its icon and color. */
export type InsightKind = 'positive' | 'warning' | 'trend' | 'suggestion' | 'info'

export type DashboardInsight = {
  id: string
  kind: InsightKind
  /** Main sentence. */
  text: string
  /** Optional second line in smaller text. */
  detail?: string
}

/**
 * Sample insights from the dashboard mockup.
 * Module 7 will generate these on the server from the real figures.
 */
export const sampleDashboardInsights: DashboardInsight[] = [
  { id: 'readiness', kind: 'positive', text: 'Readiness at 78.7% (+3.8 pp)' },
  {
    id: 'action-needed',
    kind: 'warning',
    text: '48 crew require immediate action',
    detail: '(expired or incomplete requirements)',
  },
  { id: 'peme-trend', kind: 'trend', text: 'PEME completion trending up (+12% WoW)' },
  { id: 'clinic-schedule', kind: 'suggestion', text: 'Optimize clinic schedule to reduce turnaround time by 18%' },
  { id: 'compliance-risk', kind: 'info', text: 'No critical compliance risk detected' },
]
