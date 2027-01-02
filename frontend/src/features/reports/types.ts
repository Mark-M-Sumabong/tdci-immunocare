import type { ApiSchemas } from '../../api/apiTypes.ts'

export type ReportOptions = ApiSchemas['ReportOptionsView']
export type ReportVolume = ApiSchemas['ReportVolumeView']
export type ReportReadiness = ApiSchemas['ReportReadinessView']
export type ReportPerformance = ApiSchemas['ReportPerformanceView']
export type ReportOnTime = ApiSchemas['ReportOnTimeView']
export type ReportClinics = ApiSchemas['ReportClinicsView']
export type ReportCost = ApiSchemas['ReportCostView']
export type ReportCurrency = ApiSchemas['ReportCurrencyView']
export type ReportAmounts = ApiSchemas['ReportAmountsView']
export type ReportCounts = ApiSchemas['ReportCountsView']
/** Both included, as "2027-01". */
export type ReportMonths = { from: string; to: string }
