import type { Money } from '../../../../../utils/money.ts'
import type { CoverageType } from '../../../types/medicalRequest.ts'

// GET /api/medical-requests/{id}/cost-coverage (medical-request-detail.md, section 17.3; medical-request-cost-tab.md).
// Every amount is the server's decimal string with its currency; this screen formats and never calculates (17.1).

/** "estimated" until actual costs exist (Part B), then "actual". Labels switch on this value only (C8). */
export type CostBasis = 'estimated' | 'actual'

/** How far the company covers the request (C4). */
export type CoverageStatus = 'Covered' | 'PartiallyCovered' | 'ExceedsLimit' | 'NotCovered'

export type CostOverviewData = {
  basis: CostBasis
  estimated: Money
  /** Part B; null until clinic billing. */
  actual: Money | null
  actualAsOf: string | null
  company: Money
  /** One decimal, e.g. "80.0". */
  companyPercent: string
  crew: Money
  crewPercent: string
}

export type CoverageDetailsData = {
  coverageType: CoverageType | null
  companySharePercent: number | null
  /** The requester changed Step 2's coverage from the policy's default. */
  changedFromPolicy: boolean
  policy: { name: string; version: number | null } | null
  /** Null: the policy has no limit. */
  limitPerRequest: Money | null
  remainingLimit: Money | null
  status: CoverageStatus
}

export type CostBreakdownRow = {
  position: number
  item: string
  provider: string | null
  /** Priced in case it is needed ("If required"). */
  conditional: boolean
  estimated: Money
  actual: Money | null
  company: Money
  crew: Money
}

export type CostBreakdownData = {
  basis: CostBasis
  /** Some components have no price at the clinic, or there is no clinic: the total is too low. */
  incomplete: boolean
  unpricedCount: number
  rows: CostBreakdownRow[]
  total: { estimated: Money; actual: Money | null; company: Money; crew: Money }
}

export type CostSlice = {
  /** Empty for "Other". */
  item: string
  amount: Money
  /** One decimal, e.g. "83.3". */
  percent: string
  /** The rows after the first three, added up by the server (Q-M4-1). */
  other?: boolean
}

export type CostDistributionData = {
  basis: CostBasis
  total: Money
  slices: CostSlice[]
}

export type CostTrackerStepId = 'estimated' | 'coverage-confirmed' | 'final-cost' | 'settlement'

export type CostTrackerStep = {
  id: CostTrackerStepId
  state: 'completed' | 'current' | 'upcoming' | 'stopped'
  at: string | null
  /** The settlement status (Part B); null until then. */
  status?: string | null
}

export type CostSettlementTrackerData = { steps: CostTrackerStep[] }

/** An insight (C9): a text key with safe parameters (amounts as "1560.00", percentages, dates, clinic names). */
export type CostInsight = {
  key: string
  tone: 'success' | 'info' | 'warning' | 'danger'
  params?: Record<string, string>
}

export type CostInsightsData = { items: CostInsight[] }

export type CostSectionData = {
  costOverview: CostOverviewData
  coverageDetails: CoverageDetailsData
  costBreakdown: CostBreakdownData
  costDistribution: CostDistributionData
  costSettlementTracker: CostSettlementTrackerData
  costInsights: CostInsightsData
}

export type CostSectionType = keyof CostSectionData

/**
 * A section with its data; without `data` when the request has no estimate yet (the empty state); or `error: true`
 * when the server couldn't build it (the others still render).
 */
export type CostSection = {
  [T in CostSectionType]: { type: T; data?: CostSectionData[T]; error?: false } | { type: T; data?: undefined; error: true }
}[CostSectionType]

export type CostTabData = {
  layout: 'default'
  basis: CostBasis
  currency: string
  sections: CostSection[]
}
