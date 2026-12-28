/**
 * English texts of the Process Tracking tab, under `medicalRequests.detail.processTracking.*`
 * (docs/architecture/medical-request-process-tracking.md; the keys of `events.*` and `waiting.*` are the API's, section
 * 15.5 of medical-request-detail.md). No text here may carry clinical detail: remarks are event summaries only (D5).
 */
export const processTrackingEn = {
  title: 'Process Tracking',
  subtitle: 'Real-time tracking of the end-to-end medical request workflow, with responsible owners, timestamps and next actions.',
  columnsLabel: 'Process tracking',
  loading: 'Loading the process tracking…',
  loadFailed: 'The process tracking couldn’t be loaded: {{message}}',
  sectionFailed: 'This section couldn’t be loaded. The rest of the tab is shown.',
  progress: {
    title: 'Workflow Progress',
    label: 'Workflow progress',
    summary: '{{completed}} of {{total}} steps completed ({{percent}}%)',
    trackerLabel: 'Process steps',
  },
  details: {
    title: 'Process Tracking Details',
    caption: 'The request’s process steps, with their status, owner, date and remarks',
    columns: {
      number: '#',
      step: 'Process Step',
      status: 'Status',
      owner: 'Owner / Responsible',
      at: 'Date & Time',
      remarks: 'Remarks / Details',
    },
    since: 'Since {{time}}',
    ownerSystem: 'System',
    ownerUnknown: 'Not recorded',
  },
  current: {
    title: 'Current Step Details',
    step: 'Process Step',
    status: 'Status',
    scheduledDate: 'Scheduled Date',
    scheduledAt: '{{date}}, {{time}}',
    clinic: 'Clinic / Facility',
    owner: 'Owner / Responsible',
    next: 'Next',
    startsWhen: 'Starts: {{when}}',
    lastStep: 'This is the last step.',
    completedTitle: 'Process completed',
    completed: 'All steps are completed.',
    completedAt: 'Completed {{time}}',
    endedTitle: 'Process ended',
    ended: 'The request ended before all steps were completed.',
    endedAt: 'Ended {{time}}',
  },
  milestones: {
    title: 'Key Milestones & Targets',
    caption: 'The process milestones with their target dates and status',
    columns: { milestone: 'Milestone', target: 'Target Date', status: 'Status' },
    setAtApproval: 'Set at approval',
    timing: { 'on-time': 'On time', late: 'Late' },
  },
  stepStatus: {
    Completed: 'Completed',
    InProgress: 'In Progress',
    Pending: 'Pending',
    Skipped: 'Skipped',
    Cancelled: 'Cancelled',
  },
  milestoneStatus: {
    Completed: 'Completed',
    Pending: 'Pending',
    DueToday: 'Due Today',
    Overdue: 'Overdue',
    Skipped: 'Skipped',
    Cancelled: 'Cancelled',
  },
  /** What happened when a step was completed, or why the request ended. */
  events: {
    created: '{{services}} request submitted',
    'created-plain': 'Request submitted',
    approved: 'Request approved for scheduling',
    'clinic-scheduled': 'Appointment confirmed at {{clinic}} on {{date}}',
    'clinic-scheduled-plain': 'Appointment confirmed',
    'medical-examination': 'Crew member checked in at {{clinic}}',
    'medical-examination-plain': 'Crew member checked in',
    'results-clearance': 'Results recorded',
    'fit-to-work': 'Request finalized and released',
    /** Only sent to viewers with `view-clearance`. */
    'fit-to-work-outcome': 'Closed – {{outcome}}',
    rejected: 'Request rejected by the approver',
    cancelled: 'Request cancelled: {{reason}}',
    'cancelled-plain': 'Request cancelled',
  },
  /** What the step in progress is waiting for. */
  waiting: {
    approved: 'Waiting for approval by {{approverRoles}}',
    'clinic-scheduled': 'Waiting for the clinic to confirm the appointment',
    'medical-examination': 'Appointment on {{date}} at {{clinic}}',
    /** The same with the appointment's time (i18next context `time`). */
    'medical-examination_time': 'Appointment on {{date}}, {{time}}, at {{clinic}}',
    'medical-examination-plain': 'Waiting for the clinic visit',
    'results-clearance': 'Waiting for the clinic’s results',
    'fit-to-work': 'Waiting for the clearance review and release',
  },
  /** Change requests and escalations, shown under the step they were submitted in (medical-request-actions.md, X-8). */
  subEvents: {
    edit: 'Edit Request',
    reschedule: 'Reschedule Request',
    escalation: 'Escalation',
    cancellation: 'Cancellation Request',
    reopen: 'Reopen Request',
    assignment: 'Responsible person',
    'crew-reminder': 'Reminder to crew',
    clarification: 'Clarification',
    unknown: 'Change request',
    /** The approval's target is paused from the question to its answer, in working days. */
    'clarification-requested': 'Round {{round}} sent',
    'clarification-answered': 'Round {{round}} answered; the approval target was paused for {{pausedDays}} days',
    'clarification-answered_brief': 'Round {{round}} answered; the approval target was paused for less than 0.1 days',
    'clarification-withdrawn': 'Round {{round}} withdrawn; the approval target was paused for {{pausedDays}} days',
    'clarification-withdrawn_brief': 'Round {{round}} withdrawn; the approval target was paused for less than 0.1 days',
    /** What an assignment or a reminder did; nothing reaches crew until a sender exists (IM-233). */
    activity: {
      assigned: 'Assigned to {{name}}',
      unassigned: '{{name}} is no longer responsible',
      queued: 'Queued',
    },
    status: {
      'in-process': 'In process',
      /** An escalation, with its level (i18next context `level`). */
      'in-process_level': 'In process at level {{level}}',
      applied: 'Approved and applied',
      rejected: 'Rejected',
      withdrawn: 'Withdrawn',
      resolved: 'Resolved',
      resolved_level: 'Resolved at level {{level}}',
      closed: 'Closed with the request',
    },
  },
  outcome: {
    cleared: 'Cleared',
    'conditionally-cleared': 'Conditionally Cleared',
    'not-cleared': 'Not Cleared',
    pending: 'Pending',
  },
  footer: {
    downloadReport: 'Download Process Report (PDF)',
    downloadReportHint: 'Opens the print dialog. Choose Save as PDF.',
  },
} as const
