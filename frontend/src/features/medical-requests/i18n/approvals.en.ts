/** The approvals queue (docs/architecture/medical-request-approvals.md), under `medicalRequests.approvals.*`. */
export const approvalsEn = {
  title: 'Approvals',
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
