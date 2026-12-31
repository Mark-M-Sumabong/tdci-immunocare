import type { StatusChecklistItem } from '../../../../components/StatusChecklist.tsx'
import { codeText, rt } from '../../hub/recordsText.ts'
import { clt, dayText, officerText } from './clearanceText.ts'
import type { Clearance } from './types.ts'

/** What a clearance needs before it can be sent, as the server last said. */
export function clearanceChecks(clearance: Clearance): StatusChecklistItem[] {
  const { readiness, validFrom, validUntil, latestValidUntil, withRestrictions, restrictions, approval } = clearance
  const dates = Boolean(validFrom && validUntil && (!latestValidUntil || validUntil <= latestValidUntil))
  const failed = clt('approve.missing')
  const item = (id: string, label: string, passed: boolean, detail?: string): StatusChecklistItem => ({ id, label, status: passed ? 'passed' : 'failed', detail: passed ? detail : (detail ?? failed) })
  return [
    ...(readiness ? [item('readiness', clt('approve.items.readiness'), readiness.ready, codeText('actions.clearance.readiness.reasons', readiness.reason))] : []),
    item('dates', clt('approve.items.dates'), dates, dates ? clt('approve.datesDetail', { from: dayText(validFrom), until: dayText(validUntil) }) : undefined),
    // Without clinical access the restrictions themselves are never sent.
    ...(clearance.status === 'draft'
      ? [item('restrictions', clt(withRestrictions ? 'approve.items.restrictions' : 'approve.items.noRestrictions'), !withRestrictions || Boolean(restrictions))]
      : []),
    item(
      'approver',
      clt('approve.items.approver'),
      approval?.available === true,
      approval ? (approval.available ? officerText(approval.officerName, approval.officerTitle) : clt('approve.unavailable', { name: approval.officerName ?? rt('none') })) : undefined,
    ),
  ]
}
