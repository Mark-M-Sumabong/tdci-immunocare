import { describe, expect, it, vi } from 'vitest'
import { hasText } from '../../../../i18n/i18n.ts'
import type { RequestDetail } from '../../types/requestDetail.ts'
import relatedActionsCode from '../../../../../../backend/src/ImmunoCare.Application/Tracking/RelatedActionsView.cs?raw'
import requestIssuesCode from '../../../../../../backend/src/ImmunoCare.Application/Tracking/RequestIssues.cs?raw'
import trackingTabsCode from '../../../../../../backend/src/ImmunoCare.Application/Tracking/TrackingTabs.cs?raw'
import { mockTrackingServices } from '../services/trackingMocks.ts'
import { LINK_TYPES, TRACKING_TABS, type RelatedAction, type TrackingCardSection, type TrackingTabContent } from '../types.ts'
import { recommendationText, reminderLabel, shortcutLabel } from './flowText.ts'
import { analysisText, columnsOf, sortSections, tabOf, trackingTabs } from './step3-details/trackingTabs.ts'
import panel from './step4-actions/ActionPanel.tsx?raw'
import { actionDoneText, actionPagePath, groupActions, needsOverview, type ActionDone } from './step4-actions/relatedActions.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

/** The server's own lists, read from its code, so a key added there without a text here fails. */
const source = (code: string, from: string) => {
  const start = code.indexOf(from)
  expect(start).toBeGreaterThan(-1)
  return code.slice(start, code.indexOf('\n}', start))
}
const constants = (code: string, from: string) => [...source(code, from).matchAll(/public const string \w+ = "([^"]+)"/g)].map((match) => match[1])

const detail = (patch: Partial<RequestDetail>) => patch as RequestDetail

describe('step 3', () => {
  it('has the notes tab only for people who may read the messages, and opens the first tab for any other address', () => {
    expect(trackingTabs(detail({ visibleTabs: ['overview', 'notes'] }))).toEqual(TRACKING_TABS)
    const tabs = trackingTabs(detail({ visibleTabs: ['overview'] }))
    expect(tabs).not.toContain('notes-communication')
    expect(tabOf('notes-communication', tabs)).toBe('request-details')
    expect(tabOf(null, tabs)).toBe('request-details')
    expect(tabOf('sla-performance', tabs)).toBe('sla-performance')
  })

  it('gives every section to who draws it, failed ones too, and keeps the order', () => {
    const sections = ['requestInformation', 'uploadedDocuments', 'slaSummary', 'requestTimeline', 'clinicScheduleDetails', 'trackingInsight'].map((type) => ({ type, error: true }))
    const sorted = sortSections(sections as TrackingTabContent['sections'])
    expect(sorted.documents.map((s) => s.type)).toEqual(['uploadedDocuments'])
    expect(sorted.sla.map((s) => s.type)).toEqual(['slaSummary'])
    const { main, side } = columnsOf(sorted.cards)
    expect(main.map((s: TrackingCardSection) => s.type)).toEqual(['requestInformation', 'clinicScheduleDetails'])
    expect(side.map((s: TrackingCardSection) => s.type)).toEqual(['requestTimeline', 'trackingInsight'])
  })

  it('says every sentence of the analysis, and leaves out one it doesn’t know', () => {
    const keys = [...constants(trackingTabsCode, 'class RequestAnalysisKeys'), ...constants(requestIssuesCode, 'class RequestIssueCodes').filter((code) => !code.startsWith('sla-'))]
    expect(keys.length).toBeGreaterThan(8)
    const say = (source: string, key: string, params: Record<string, string> = {}) => analysisText({ source, key, tone: 'info', params })
    for (const key of keys) {
      const text = say('request', key, { change: 'Reschedule', completed: '2', total: '6', step: 'Clinic Scheduled' })
      expect(text, key).not.toBe('')
      expect(text, key).not.toMatch(/\{\{/)
    }
    expect(say('request', 'change-pending', { change: 'Reschedule' })).toBe('A change is waiting for approval: Reschedule Request.')
    expect(say('sla', 'on-track', { days: '3' })).toMatch(/^On track/)
    expect(say('request', 'newer')).toBe('')
  })

  it('has a name for every tab', () => {
    expect(TRACKING_TABS.filter((tab) => !hasText(`medicalRequests.tracking.track.details.tabs.${tab}`))).toEqual([])
    expect(constants(trackingTabsCode, 'class TrackingTabNames').filter((tab) => !(TRACKING_TABS as readonly string[]).includes(tab))).toEqual([])
  })
})

describe('step 4', () => {
  const catalog = source(relatedActionsCode, 'class RelatedActionCatalog')
  const action = (code: string, opens = 'panel', group = 'request'): RelatedAction => ({ code, group, opens, available: true })

  it('has a name for every action, and a page for each one that needs it', () => {
    const codes = [...catalog.matchAll(/(?:Request|Status)\("([a-z-]+)"/g)].map((match) => match[1])
    expect(codes.length).toBe(14)
    expect([...codes, 'assign', 'remind-crew', 'add-note', 'link'].filter((code) => shortcutLabel(code) === null)).toEqual([])
    const pages = [...catalog.matchAll(/\("([a-z-]+)", RelatedActionOpens\.Page\)/g)].map((match) => actionPagePath(7, action(match[1], 'page')))
    expect(pages).toEqual(['/medical-requests/7/edit?from=team', '/medical-requests/7/escalate?from=team', '/medical-requests/7/cancel?from=team'])
    expect(actionPagePath(7, action('cancel'))).toBeNull()
  })

  it('has a form for every action without a page', () => {
    const codes = [...catalog.matchAll(/(?:Request|Status)\("([a-z-]+)"(, RelatedActionOpens\.Page)?/g)].filter((match) => !match[2]).map((match) => match[1])
    expect([...codes, 'assign', 'remind-crew', 'add-note', 'link'].filter((code) => !panel.includes(`case '${code}':`))).toEqual([])
    expect(needsOverview('check-in')).toBe(true)
    expect(needsOverview('correct-results')).toBe(true)
    expect(needsOverview('assign')).toBe(false)
  })

  it('groups the next-step commands, without empty groups', () => {
    const groups = groupActions([action('reschedule'), action('approve', 'panel', 'status'), action('link')])
    expect(groups.map((group) => [group.key, group.actions.map((a) => a.code)])).toEqual([
      ['status', ['approve']],
      ['request', ['reschedule', 'link']],
    ])
    expect(groupActions([action('link')]).map((group) => group.key)).toEqual(['request'])
    expect(groupActions([])).toEqual([])
  })

  it('has a text for every recommendation, reminder and link type', () => {
    const keys = constants(relatedActionsCode, 'class RecommendationKeys')
    expect(keys.length).toBeGreaterThan(15)
    expect(keys.filter((key) => recommendationText(key) === null)).toEqual([])
    expect(recommendationText('newer')).toBeNull()
    expect(['appointment', 'documents', 'contact-us'].filter((code) => reminderLabel(code) === code)).toEqual([])
    expect(LINK_TYPES.filter((type) => !hasText(`medicalRequests.tracking.track.actions.link.types.${type}`))).toEqual([])
  })

  it('says what was done, and that a reminder is only queued', () => {
    const kinds: ActionDone[] = [
      { kind: 'approved' },
      { kind: 'cancelled' },
      { kind: 'checkedIn' },
      { kind: 'submitted' },
      { kind: 'draft' },
      { kind: 'noteAdded' },
      { kind: 'unassigned' },
      { kind: 'linked' },
      { kind: 'unlinked' },
      { kind: 'finalized', team: 'Crewing Operations' },
      { kind: 'assigned', name: 'Ana Reyes', looksClinical: false },
    ]
    for (const done of kinds) {
      expect(actionDoneText(done).title, done.kind).not.toMatch(/^medicalRequests|\{\{/)
    }
    const reminded = actionDoneText({ kind: 'reminded', nextAt: '2026-12-28T02:00:00Z', looksClinical: false })
    expect(reminded.title).toMatch(/queued/)
    expect(reminded.message).toMatch(/doesn’t receive it.*next reminder is possible from/)
  })
})

describe('the commands, as the screens use them', () => {
  it('shows an assignment on the next load, and refuses one made against an older state', async () => {
    const services = mockTrackingServices()
    expect((await services.actions.get(6)).recommendations.map((r) => r.key)).toContain('assign')
    await services.commands.assign(6, { assigneeUserId: 2, previousAssigneeUserId: null, note: null }, 'a')
    expect((await services.tracking.get(6)).assignee?.userId).toBe(2)
    expect((await services.actions.get(6)).recommendations).toEqual([])
    await expect(services.commands.assign(6, { assigneeUserId: 1, previousAssigneeUserId: null, note: null }, 'b')).rejects.toMatchObject({ code: 'stale' })
  })

  it('keeps a reminder that has to wait in the list, with when the next one is possible', async () => {
    const services = mockTrackingServices()
    await services.commands.remindCrew(6, { template: 'contact-us', note: null }, 'a')
    const related = await services.actions.get(6)
    expect(related.actions.find((a) => a.code === 'remind-crew')).toMatchObject({ available: false })
    expect(related.reminder?.nextAt).not.toBeNull()
    await expect(services.commands.remindCrew(6, { template: 'contact-us', note: null }, 'b')).rejects.toMatchObject({ code: 'reminder-limit' })
  })

  it('links a pair once, whichever side asks', async () => {
    const services = mockTrackingServices()
    await services.commands.link(8, { requestId: 4, type: 'FollowUp' }, 'a')
    await expect(services.commands.link(4, { requestId: 8, type: 'Related' }, 'b')).rejects.toMatchObject({ code: 'already-linked' })
    await expect(services.commands.link(8, { requestId: 7, type: 'Duplicate' }, 'c')).rejects.toMatchObject({ kind: 'validation' })
  })
})
