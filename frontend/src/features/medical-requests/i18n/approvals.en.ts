import { approvalsQueueEn } from './approvalsQueue.en.ts'
import { clarificationsEn } from './clarifications.en.ts'

/** The approvals queue (docs/architecture/medical-request-approvals.md), under `medicalRequests.approvals.*`. */
export const approvalsEn = {
  title: 'Approvals',
  views: { label: 'What to approve', approvals: 'New requests', queue: 'Approvals queue', changes: 'Changes', clarifications: 'Clarifications', 'crew-records': 'Crew records' },
  changes: {
    subtitle: 'Changes and escalations waiting for you, the earliest due first. Open one to decide.',
    showLabel: 'Show',
    show: { pending: 'Waiting for you', decided: 'Your decisions' },
    captions: { pending: 'Changes and escalations waiting for you', decided: 'Your last decisions, newest first' },
    columns: { request: 'Request', crew: 'Crew member', change: 'Change', reason: 'Reason', submitted: 'Submitted', due: 'Due', decision: 'Your decision', decided: 'Decided' },
    asks: { Approve: 'Approve, level {{level}}', Acknowledge: 'Acknowledge, level {{level}}', Resolve: 'Resolve, level {{level}}' },
    level: 'Level {{level}}',
    overdue: 'Overdue',
    count_one: '{{count}} item',
    count_other: '{{count}} items',
    loading: 'Loading the changes…',
    loadFailed: 'The changes couldn’t be loaded.',
    decidedLimit: 'Your last {{count}} approval decisions. What you did on an escalation is on its own page.',
    empty: {
      pending: {
        title: 'Nothing is waiting for you',
        text: 'A change or an escalation appears here when it is your turn. Which role decides each step is set by your company.',
      },
      decided: { title: 'No decisions yet', text: 'Changes you approve, reject or acknowledge are listed here.' },
    },
  },
  /** The queue of medical-request-actions.md, Part 3. */
  queue: approvalsQueueEn,
  clarifications: clarificationsEn,
  subtitle: 'Requests waiting for your approval, most urgent first. Your own requests are approved by someone else.',
  caption: 'Requests waiting for approval',
  searchLabel: 'Search the approval queue',
  sort: {
    priority: 'Priority',
    waiting: 'Waiting longest',
    target: 'Target completion',
  },
  tabsLabel: 'Filter by priority',
  tabs: {
    all: 'All',
    critical: 'Critical',
    urgent: 'Urgent',
    standard: 'Standard',
  },
  columns: {
    request: 'Request',
    crew: 'Crew member',
    purpose: 'Purpose',
    priority: 'Priority',
    requestedBy: 'Requested by',
    waiting: 'Waiting',
    target: 'Target',
  },
  waitingDays_one: '{{days}} working day',
  waitingDays_other: '{{days}} working days',
  unknownRequester: 'Unknown',
  pagesLabel: 'Approval queue pages',
  loading: 'Loading the approval queue…',
  loadFailed: 'The approval queue couldn’t be loaded.',
  forbidden: 'You can’t approve or reject requests, so there is no approval queue for you.',
  empty: {
    none: {
      title: 'No requests are waiting for your approval',
      text: 'Submitted requests appear here until they are approved or rejected.',
    },
    tab: {
      title: 'Nothing here',
      text: 'No requests of this priority are waiting.',
    },
    search: {
      title: 'No matches',
      text: 'No waiting requests match “{{search}}”.',
    },
    ownPending_one: 'You have {{count}} request of your own waiting for approval. Someone else approves it; follow it in My Requests.',
    ownPending_other: 'You have {{count}} requests of your own waiting for approval. Someone else approves them; follow them in My Requests.',
    openMyRequests: 'Open My Requests',
  },
} as const
