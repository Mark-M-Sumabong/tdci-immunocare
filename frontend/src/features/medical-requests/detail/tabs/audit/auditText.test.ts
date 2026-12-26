import { describe, expect, it } from 'vitest'
import { accessLine, categoryLabel, eventDetail, eventLabel, fieldList, onBehalfOfText, performerParts, versionChanges } from './auditText.ts'

const row = (code: string, params: Record<string, string> = {}, generic = false) => ({
  labelKey: code,
  detailKey: generic ? `${code}.generic` : code,
  params,
})

describe('eventDetail', () => {
  it('fills the template with the server’s display values', () => {
    expect(eventDetail(row('request.submitted', { number: 'MR-2026-0142' }))).toBe('Submitted as MR-2026-0142')
    expect(eventDetail(row('examination.checked-in', { clinic: 'Bayview Diagnostics' }))).toBe('Checked in at Bayview Diagnostics')
  })

  it('names the document stage; a stage this screen doesn’t know is shown as sent', () => {
    const uploaded = (stage: string) => eventDetail(row('document.uploaded', { documentType: 'Valid ID / Passport', stage }))
    expect(uploaded('request-creation')).toBe('Valid ID / Passport uploaded (Request creation)')
    expect(uploaded('results-clearance')).toBe('Valid ID / Passport uploaded (Results & clearance)')
    expect(uploaded('new-stage')).toBe('Valid ID / Passport uploaded (new-stage)')
  })

  it('describes communication rows in words, never with message text', () => {
    expect(eventDetail(row('communication.thread-created', { audience: 'Clinic', sensitivity: 'Standard' }))).toBe('Started a thread (Clinic)')
    expect(eventDetail(row('communication.thread-created', { audience: 'InternalTeam', sensitivity: 'Clinical' }))).toBe(
      'Started a Clinical thread (Internal Team)',
    )
    expect(eventDetail(row('communication.thread-updated', { audience: 'Crew', change: 'renamed,closed' }))).toBe('Crew thread renamed and closed')
    expect(eventDetail(row('communication.message-posted', { audience: 'InternalTeam', attachments: '0', mentions: '0' }))).toBe(
      'Posted in the Internal Team thread',
    )
    expect(eventDetail(row('communication.message-posted', { audience: 'InternalTeam', attachments: '2', mentions: '1' }))).toBe(
      'Posted in the Internal Team thread (2 files, 1 mention)',
    )
    expect(eventDetail(row('communication.message-recorded', { audience: 'Clinic', source: 'InPerson' }))).toBe(
      'Recorded a message received in the Clinic thread (In person)',
    )
    expect(eventDetail(row('communication.note-item-created', { kind: 'Action', change: 'from-message' }))).toBe('Action added from a message')
    expect(eventDetail(row('communication.note-item-created', { kind: 'Decision', change: 'direct' }))).toBe('Decision added')
    expect(eventDetail(row('communication.note-item-updated', { kind: 'Action', change: 'assigned,done' }))).toBe('Action assigned and marked done')
    expect(eventDetail(row('communication.approver-notified', { recipients: '2' }))).toBe('Approvers notified: 2')
    expect(eventDetail(row('communication.message-posted', {}, true))).toBe('Activity in a clinical thread')
    expect(eventLabel(row('communication.crew-update-sent'))).toBe('Update to crew queued')
  })

  it('describes request actions by kind and level only', () => {
    expect(eventDetail(row('change-request.submitted', { kind: 'Reschedule' }))).toBe('Reschedule request submitted')
    expect(eventDetail(row('change-request.step-approved', { kind: 'Edit', level: '1' }))).toBe('Edit request approved at level 1')
    expect(eventDetail(row('change-request.step-rejected', { kind: 'Cancellation', level: '2' }))).toBe('Cancellation request rejected at level 2')
    expect(eventDetail(row('change-request.applied', { kind: 'Edit' }))).toBe('Edit request approved and applied')
    expect(eventDetail(row('change-request.step-approved', { level: '1' }))).toBe('Approved at level 1')
    expect(eventDetail(row('change-request.submitted', {}, true))).toBe('Change request submitted')
    expect(categoryLabel('Actions')).toBe('Change Requests')
  })

  it('describes assignments, crew reminders and links without naming a person or another request', () => {
    expect(eventDetail(row('assignment.changed', { change: 'assigned' }))).toBe('Responsible person assigned')
    expect(eventDetail(row('assignment.changed', { change: 'reassigned' }))).toBe('Assigned to another person')
    expect(eventDetail(row('assignment.changed', { change: 'unassigned' }))).toBe('Responsible person removed')
    expect(eventDetail(row('assignment.changed'))).toBe('Responsible person changed')
    expect(eventDetail(row('reminder.crew-sent', { kind: 'contact-us' }))).toBe('Reminder queued: please contact us')
    expect(eventDetail(row('link.created', { kind: 'follow-up-of' }))).toBe('Linked to another request: follow-up of')
    expect(eventDetail(row('link.removed', { kind: 'replaced-by' }))).toBe('Link to another request removed: replaced by')
    expect(eventLabel(row('link.created'))).toBe('Request linked')
  })

  it('describes an escalation by its level only', () => {
    expect(eventLabel(row('escalation.opened'))).toBe('Request escalated')
    expect(eventDetail(row('escalation.opened', { level: '1' }))).toBe('Escalated to level 1')
    expect(eventDetail(row('escalation.escalated-further', { level: '2' }))).toBe('Escalated further to level 2')
    expect(eventDetail(row('escalation.closed', { level: '2' }))).toBe('Closed with the request, at level 2')
  })

  it('shows the generic text for a .generic key, even if parameters came with it', () => {
    expect(eventDetail(row('results.recorded', { clearance: 'Cleared' }, true))).toBe('Results recorded')
    expect(eventDetail({ labelKey: 'document.uploaded', detailKey: 'document.uploaded.generic', params: { documentType: 'HIV Test' } })).toBe(
      'Clinical document uploaded',
    )
  })

  it('formats dates, times, field names and amounts', () => {
    expect(eventDetail(row('schedule.confirmed', { clinic: 'Harbour', date: '2026-12-07', time: '08:30' }))).toBe(
      'Confirmed at Harbour on Dec 7, 2026 at 8:30 AM',
    )
    expect(eventDetail(row('request.edited', { fields: 'priority,remarks' }))).toBe('Changed priority and remarks')
    expect(eventDetail(row('cost.estimated', { reason: 'Approved', amount: '8200.00', currency: 'PHP' }))).toBe('Estimate at approval: ₱8,200.00')
  })

  it('uses the shorter form when an optional value is absent, never an empty placeholder', () => {
    expect(eventDetail(row('request.cancelled', { reason: 'Crew unavailable' }))).toBe('Cancelled: Crew unavailable')
    expect(eventDetail(row('request.cancelled'))).toBe('Cancelled')
    expect(eventDetail(row('request.reopened', { number: 'MR-2026-000300' }))).toBe('Reopened as MR-2026-000300')
    expect(eventDetail(row('approval.rejected', { hasReason: 'true' }))).toBe('Rejected (reason recorded)')
    expect(eventDetail(row('approval.rejected', { hasReason: 'false' }))).toBe('Rejected')
    expect(eventDetail(row('schedule.confirmed', { clinic: '', date: '2026-12-07', time: '08:30' }))).toBe('Confirmed at — on Dec 7, 2026 at 8:30 AM')
  })

  it('adds waived procedures, and their reasons only when the server sent them', () => {
    expect(eventDetail(row('examination.progress', { changed: '6', waived: '0' }))).toBe('6 procedures updated')
    expect(eventDetail(row('examination.progress', { changed: '6', waived: '1' }))).toBe('6 procedures updated, 1 waived')
    expect(eventDetail(row('examination.progress', { changed: '6', waived: '1', waiveReasons: 'Not applicable' }))).toBe(
      '6 procedures updated, 1 waived (Not applicable)',
    )
  })

  it('says whether a requirement applies', () => {
    expect(eventDetail(row('document.applicability-set', { documentType: 'Yellow Card', applies: 'false' }))).toBe('Yellow Card marked as not required')
    expect(eventDetail(row('document.applicability-set', { documentType: 'Yellow Card', applies: 'true' }))).toBe('Yellow Card marked as required')
  })

  it('never shows a raw key for a code this screen doesn’t know', () => {
    expect(eventLabel(row('telemetry.pinged'))).toBe('Other activity')
    expect(eventDetail(row('telemetry.pinged', { secret: 'x' }))).toBe('Details of this activity aren’t shown here.')
    expect(eventDetail(row('telemetry.pinged', {}, true))).toBe('Details of this activity aren’t shown here.')
  })
})

describe('the other texts', () => {
  it('names categories, keeping an unknown one as sent', () => {
    expect(categoryLabel('Examination')).toBe('Examination')
    expect(categoryLabel('Billing')).toBe('Billing')
  })

  it('lists fields, keeping unknown keys', () => {
    expect(fieldList(['clinic', 'appointment'])).toBe('clinic and appointment')
    expect(fieldList(['priority', 'newThing', 'remarks'])).toBe('priority, newThing, and remarks')
  })

  it('shows "System" for automated actions and the roles at the time for users', () => {
    expect(performerParts({ kind: 'System', name: null, roles: [] })).toEqual({ name: 'System', role: null })
    expect(performerParts({ kind: 'User', name: 'Ana Reyes', roles: ['Approver', 'Crewing'] })).toEqual({ name: 'Ana Reyes', role: 'Approver, Crewing' })
  })

  it('says on whose behalf a message was recorded', () => {
    expect(onBehalfOfText(null)).toBeNull()
    expect(onBehalfOfText({ kind: 'ClinicContact', name: 'Dr. Cruz', source: 'Phone' })).toBe('Recorded on behalf of Dr. Cruz via Phone')
    expect(onBehalfOfText({ kind: 'CrewMember', name: 'J. Dela Cruz', source: null })).toBe('Recorded on behalf of J. Dela Cruz')
  })

  it('describes versions and access-log lines', () => {
    expect(versionChanges({ changeKey: 'submitted', fields: [] })).toBe('Initial request submitted')
    expect(versionChanges({ changeKey: 'rescheduled', fields: ['clinic', 'appointment'] })).toBe('Rescheduled (clinic and appointment)')
    expect(versionChanges({ changeKey: 'future-change', fields: [] })).toBe('Request updated')
    expect(accessLine({ action: 'View', count: 1 })).toBe('Viewed · 1 time')
    expect(accessLine({ action: 'Download', count: 3 })).toBe('Downloaded · 3 times')
  })
})
