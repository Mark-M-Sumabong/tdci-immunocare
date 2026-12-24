import type { ProcessTrackingTabData, ProcessTrackingRow } from '../types.ts'
import type { ProcessTrackingService } from './processTrackingService.ts'

type StepRow = Extract<ProcessTrackingRow, { kind: 'step' }>

const pending = (row: Omit<StepRow, 'kind' | 'status' | 'at' | 'remark'>, description: string): ProcessTrackingRow => ({
  kind: 'step',
  status: 'Pending',
  at: null,
  remark: { text: description },
  ...row,
})

/** An Approved request waiting for the clinic to confirm, as the API answers it (made-up people and clinic). */
export const sampleProcessTracking: ProcessTrackingTabData = {
  layout: 'default',
  sections: [
    {
      type: 'workflowProgress',
      data: {
        completed: 2,
        total: 6,
        percent: 33,
        steps: [
          { key: 'created', name: 'Request Created', state: 'completed' },
          { key: 'approved', name: 'Approval', state: 'completed' },
          { key: 'clinic-scheduled', name: 'Clinic Scheduling', state: 'current' },
          { key: 'medical-examination', name: 'Medical Examination', state: 'upcoming' },
          { key: 'results-clearance', name: 'Results & Clearance', state: 'upcoming' },
          { key: 'fit-to-work', name: 'Fit-to-Work / Final', state: 'upcoming' },
        ],
      },
    },
    {
      type: 'processTrackingDetails',
      data: {
        rows: [
          {
            kind: 'step',
            key: 'created',
            number: 1,
            name: 'Request Created',
            status: 'Completed',
            owner: { kind: 'person', person: 'Maria Lopez', role: 'HR – Planning & Deployment' },
            at: '2026-12-07T01:31:39Z',
            remark: { key: 'events.created', params: { services: 'PEME' } },
          },
          {
            kind: 'step',
            key: 'approved',
            number: 2,
            name: 'Approval',
            status: 'Completed',
            owner: { kind: 'person', person: 'Dr. Ana Cruz', role: 'Medical Officer' },
            at: '2026-12-07T03:05:00Z',
            remark: { key: 'events.approved', params: {} },
          },
          {
            kind: 'step',
            key: 'clinic-scheduled',
            number: 3,
            name: 'Clinic Scheduling',
            status: 'InProgress',
            owner: { kind: 'responsible', person: null, role: 'Clinic / Medical Provider' },
            at: '2026-12-07T03:05:00Z',
            remark: { key: 'waiting.clinic-scheduled', params: {} },
          },
          pending(
            { key: 'medical-examination', number: 4, name: 'Medical Examination', owner: { kind: 'responsible', person: null, role: 'Clinic / Medical Provider' } },
            'The crew member attends the clinic for the examination and tests.',
          ),
          pending(
            { key: 'results-clearance', number: 5, name: 'Results & Clearance', owner: { kind: 'responsible', person: null, role: 'Clinic / Medical Officer' } },
            'The results are recorded and the clearance is decided.',
          ),
          pending(
            { key: 'fit-to-work', number: 6, name: 'Fit-to-Work / Final', owner: { kind: 'responsible', person: null, role: 'HR – Planning & Deployment' } },
            'The request is finalized and released to deployment.',
          ),
        ],
      },
    },
    {
      type: 'currentStepDetails',
      data: {
        step: { key: 'clinic-scheduled', name: 'Clinic Scheduling', status: 'InProgress' },
        scheduledDate: null,
        clinic: 'HealthFirst Medical Center',
        owner: 'Clinic / Medical Provider',
        next: { name: 'Medical Examination', startsWhen: 'At the scheduled clinic visit' },
        closed: null,
      },
    },
    {
      type: 'keyMilestones',
      data: {
        rows: [
          { key: 'created', name: 'Request Created', targetDate: '2026-12-08', status: 'Completed', timing: 'on-time' },
          { key: 'approved', name: 'Approval', targetDate: '2026-12-09', status: 'Completed', timing: 'on-time' },
          { key: 'clinic-scheduled', name: 'Clinic Scheduling', targetDate: '2026-12-08', status: 'DueToday', timing: null },
          { key: 'medical-examination', name: 'Medical Examination', targetDate: '2026-12-09', status: 'Pending', timing: null },
          { key: 'results-clearance', name: 'Results & Clearance', targetDate: '2026-12-10', status: 'Pending', timing: null },
          { key: 'fit-to-work', name: 'Fit-to-Work / Final', targetDate: '2026-12-11', status: 'Pending', timing: null },
        ],
      },
    },
  ],
}

/** For tests and previews: answers `tab` (the sample by default) after `delayMs`, or fails with `error`. */
export function mockProcessTrackingService(options: { tab?: ProcessTrackingTabData; delayMs?: number; error?: Error } = {}): ProcessTrackingService {
  const { tab = sampleProcessTracking, delayMs = 150, error } = options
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
