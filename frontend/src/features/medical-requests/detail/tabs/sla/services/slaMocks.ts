import type { SlaTabData, StepPerformanceRow } from '../types.ts'
import type { SlaService } from './slaService.ts'

/**
 * An Approved request waiting for the clinic, as the API answers it for a viewer with the analytics permission
 * (made-up clinic and figures; section 16.4's example).
 */
export const sampleSla: SlaTabData = {
  layout: 'default',
  sections: [
    {
      type: 'slaSummary',
      data: {
        status: 'OnTrack',
        targetWorkingDays: 5,
        startedAt: '2026-12-07T03:05:00Z',
        dueDate: '2026-12-14',
        elapsedDays: 1.4,
        remaining: { days: 3.6, overdue: false },
        stoppedAt: null,
      },
    },
    {
      type: 'slaProgress',
      data: {
        elapsedDays: 1.4,
        targetWorkingDays: 5,
        percent: 28,
        steps: [
          { key: 'created', name: 'Request Created', state: 'completed', durationDays: 0.4, targetDays: 0.5 },
          { key: 'approved', name: 'Approval', state: 'completed', durationDays: 1.3, targetDays: 1 },
          { key: 'clinic-scheduled', name: 'Clinic Scheduling', state: 'current', durationDays: 0.6, targetDays: 1 },
          { key: 'medical-examination', name: 'Medical Examination', state: 'upcoming', durationDays: null, targetDays: 1 },
          { key: 'results-clearance', name: 'Results & Clearance', state: 'upcoming', durationDays: null, targetDays: 1 },
          { key: 'fit-to-work', name: 'Fit-to-Work / Final', state: 'upcoming', durationDays: null, targetDays: 0.5 },
        ],
      },
    },
    {
      type: 'stepPerformance',
      data: {
        rows: [
          row(1, 'created', 'Request Created', 0.5, 0.4, -0.1, 'OnTime', 'Completed'),
          row(2, 'approved', 'Approval', 1, 1.3, 0.3, 'OnTime', 'Completed'),
          { ...row(3, 'clinic-scheduled', 'Clinic Scheduling', 1, 0.6, null, 'InProgress', 'InProgress'), inProgress: true },
          row(4, 'medical-examination', 'Medical Examination', 1, null, null, 'NotStarted', 'Pending'),
          row(5, 'results-clearance', 'Results & Clearance', 1, null, null, 'NotStarted', 'Pending'),
          row(6, 'fit-to-work', 'Fit-to-Work / Final', 0.5, null, null, 'NotStarted', 'Pending'),
        ],
      },
    },
    {
      type: 'slaInsights',
      data: {
        items: [
          { key: 'on-track', tone: 'success', params: { days: '3.6' } },
          { key: 'step-slower', tone: 'warning', params: { step: 'Approval', days: '0.3' } },
          { key: 'next-critical-steps', tone: 'info', params: { step: 'Clinic Scheduling', next: 'Medical Examination' } },
        ],
      },
    },
    { type: 'slaCountdown', data: { kind: 'running', days: 3.6, dueDate: '2026-12-14', status: 'OnTrack' } },
    {
      type: 'slaRequestPerformance',
      data: { status: 'OnTrack', projectedDelayDays: null, projectedCompletion: '2026-12-10', risk: 'Low', usesCompanyHistory: false },
    },
    {
      type: 'slaTrend',
      data: {
        purpose: 'PEME',
        months: [
          { month: '2026-07', completed: 12, compliancePercent: 92, notEnoughData: false },
          { month: '2026-08', completed: 4, compliancePercent: null, notEnoughData: true },
          { month: '2026-09', completed: 15, compliancePercent: 80, notEnoughData: false },
          { month: '2026-10', completed: 18, compliancePercent: 100, notEnoughData: false },
          { month: '2026-11', completed: 19, compliancePercent: 89, notEnoughData: false },
          { month: '2026-12', completed: 3, compliancePercent: null, notEnoughData: true },
        ],
      },
    },
    {
      type: 'performanceMetricsYtd',
      data: {
        purpose: 'PEME',
        year: 2026,
        totalRequests: 140,
        compliancePercent: 91,
        averageCycleDays: 3.8,
        onTime: 127,
        delayed: 13,
        delayedPercent: 9,
        notEnoughData: false,
      },
    },
    {
      type: 'relatedPerformance',
      data: {
        clinic: { name: 'Example Medical Clinic', averageDays: 1.2, sample: 34, notEnoughData: false },
        approval: { averageDays: 0.8, sample: 140, notEnoughData: false },
        overallCycle: { purpose: 'PEME', averageDays: null, sample: 4, notEnoughData: true },
      },
    },
  ],
}

function row(
  number: number,
  key: StepPerformanceRow['key'],
  name: string,
  targetDays: number,
  actualDays: number | null,
  varianceDays: number | null,
  timeliness: StepPerformanceRow['timeliness'],
  status: StepPerformanceRow['status'],
): StepPerformanceRow {
  return { number, key, name, targetDays, actualDays, varianceDays, timeliness, status, inProgress: false, notRecorded: false }
}

/** For tests and previews: answers `tab` (the sample by default) after `delayMs`, or fails with `error`. */
export function mockSlaService(options: { tab?: SlaTabData; delayMs?: number; error?: Error } = {}): SlaService {
  const { tab = sampleSla, delayMs = 150, error } = options
  return {
    get: (_id, signal) =>
      new Promise((resolve, reject) => {
        const timer = window.setTimeout(() => (error ? reject(error) : resolve(structuredClone(tab))), delayMs)
        signal?.addEventListener('abort', () => {
          window.clearTimeout(timer)
          reject(new DOMException('Aborted', 'AbortError'))
        })
      }),
  }
}
