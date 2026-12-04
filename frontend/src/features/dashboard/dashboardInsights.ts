/** How an insight is shown: decides its icon and color. */
export type InsightKind = 'positive' | 'warning' | 'trend' | 'suggestion' | 'info'

export type DashboardInsight = {
  id: string
  kind: InsightKind
  /** Main sentence. */
  text: string
  /** Optional second line in smaller text. */
  detail?: string | null
}
