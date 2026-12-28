import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../../services/http.ts'
import { ClarificationBanner } from '../../detail/ClarificationBanner.tsx'
import { mockClarificationServices, sampleClarifications, sampleOptions } from '../services/clarificationsMocks.ts'
import { formProblems, initialForm, toggle, toInput } from './clarificationForm.ts'
import { ClarificationRecommendationCard } from './ClarificationRecommendationCard.tsx'
import { clarificationsListQuery, pageCounts, queueCountsQuery, readClarificationsQuery, writeClarificationsQuery } from './clarificationsQuery.ts'
import { ClarificationsTable } from './ClarificationsTable.tsx'
import { answerTime, classifyClarificationProblem, recommendations, respondWithin } from './clarificationText.ts'
import { ClarificationTabs } from './ClarificationTabs.tsx'
import { RevisionDiff } from './RevisionDiff.tsx'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-28'
const [askedOfMe, , answered] = sampleClarifications()

describe('the address', () => {
  it('reads back what it wrote, and drops what it does not know', () => {
    const search = 'tab=revised&q=ana&department=5&priority=urgent&range=7d&page=2'
    expect(writeClarificationsQuery(readClarificationsQuery(`?${search}`))).toBe(search)
    expect(readClarificationsQuery('?tab=approved&page=0')).toMatchObject({ tab: 'clarification', page: 1 })
    expect(writeClarificationsQuery(readClarificationsQuery(''))).toBe('')
  })

  it('sends the queue’s filters, and asks the queue only for counts', () => {
    const query = readClarificationsQuery('?tab=pending-response&q=ana&range=7d')
    expect(clarificationsListQuery(query, TODAY)).toMatchObject({ tab: 'pending-response', q: 'ana', from: '2026-12-22', to: TODAY, page: 1 })
    expect(queueCountsQuery(query, TODAY)).toMatchObject({ tab: 'all', q: 'ana', page: 1_000_000, pageSize: 1 })
  })
})

describe('the tabs', () => {
  const counts = pageCounts({ clarification: 3, pendingResponse: 2, revised: 1 }, null)
  const tabs = (queue: boolean) => renderToStaticMarkup(createElement(ClarificationTabs, { active: 'clarification', counts, queue, onTab: () => undefined }))

  it('lead to the queue only for whoever has it', () => {
    expect(tabs(true)).toContain('For My Approval')
    expect(tabs(false)).not.toContain('For My Approval')
    expect(tabs(false)).toContain('Revised Requests')
  })

  it('leave a count out that isn’t known', () => {
    expect(counts).toMatchObject({ all: undefined, pending: undefined, 'pending-response': 2 })
  })
})

describe('the form', () => {
  it('starts with whoever the server preselects', () => {
    expect(initialForm(sampleOptions(9))).toEqual({ reasonCode: '', message: '', recipientUserIds: [1], crewUpdate: false })
  })

  it('continues a draft, without anyone or any reason no longer offered', () => {
    const draft = { reasonCode: 'gone', message: 'Hello', recipientUserIds: [2, 99], files: [], crewUpdate: true }
    expect(initialForm(sampleOptions(9, { draft }))).toEqual({ reasonCode: '', message: 'Hello', recipientUserIds: [2], crewUpdate: true })
    expect(initialForm(sampleOptions(9, { draft, crewUpdateAllowed: false })).crewUpdate).toBe(false)
  })

  it('needs a reason, a message and someone who can answer', () => {
    const { recipients } = sampleOptions(9)
    const form = { reasonCode: '', message: '  ', recipientUserIds: [], crewUpdate: false }
    expect(formProblems(form, recipients)).toEqual({ reasonCode: { key: 'reasonMissing' }, message: { key: 'messageMissing' }, recipientUserIds: { key: 'recipientsMissing' } })
    const filled = { ...form, reasonCode: 'deployment', message: 'When?' }
    expect(formProblems({ ...filled, recipientUserIds: [4] }, recipients)).toEqual({ recipientUserIds: { key: 'nobodyAnswers' } })
    expect(formProblems({ ...filled, recipientUserIds: [4, 1] }, recipients)).toEqual({})
    const many = Array.from({ length: 21 }, (_, index) => ({ ...recipients[0], userId: index + 1 }))
    expect(formProblems({ ...filled, recipientUserIds: many.map((person) => person.userId) }, many)).toEqual({ recipientUserIds: { key: 'tooMany', count: 20 } })
  })

  it('chooses each person once', () => {
    expect(toggle(toggle([1], 2, true), 2, true)).toEqual([1, 2])
    expect(toggle([1, 2], 1, false)).toEqual([2])
  })
})

describe('the texts', () => {
  it('say the time to answer in days, or in hours when it isn’t whole days', () => {
    expect(respondWithin({ responseWorkingHours: 8, hoursPerWorkingDay: 8 })).toBe('Response required within 1 business day')
    expect(respondWithin({ responseWorkingHours: 16, hoursPerWorkingDay: 8 })).toBe('Response required within 2 business days')
    expect(respondWithin({ responseWorkingHours: 4, hoursPerWorkingDay: 8 })).toBe('Response required within 4 office hours')
  })

  it('say what is left, or how late it is', () => {
    expect(answerTime({ ...askedOfMe.time!, minutes: 240, overdue: false })).toBe('4h left to answer')
    expect(answerTime(askedOfMe.time!)).toContain('Overdue')
  })

  it('suggest asking only about checks that don’t pass', () => {
    const checks = [
      { key: 'request-information', state: 'Pass', reason: 'complete', params: {} },
      { key: 'clinic', state: 'Warning', reason: 'no-clinic', params: {} },
    ] as const
    expect(recommendations(checks.map((check) => ({ ...check }))).map((item) => item.key)).toEqual(['clinic'])
    expect(renderToStaticMarkup(createElement(ClarificationRecommendationCard, { checks: [] }))).toContain('Every check passed')
  })

  it('show a revision’s fields and documents, or that nothing changed', () => {
    const html = renderToStaticMarkup(createElement(RevisionDiff, { changes: answered.changes }))
    expect(html).toContain('Passport replaced')
    expect(html).toContain('Jan 12, 2027')
    expect(renderToStaticMarkup(createElement(RevisionDiff, { changes: null }))).toContain('wasn’t changed')
  })
})

describe('a refusal', () => {
  it('keeps the key only when no answer came', () => {
    expect(classifyClarificationProblem(new TypeError('network'), []).keepKey).toBe(true)
    expect(classifyClarificationProblem(new ApiProblem('conflict', 409, 'x', { code: 'clarification-open' }), [])).toMatchObject({ keepKey: false, changed: true, code: 'clarification-open' })
  })

  it('names who decided first', () => {
    const problem = classifyClarificationProblem(new ApiProblem('conflict', 409, 'x', { code: 'already-decided', decided: { by: 'Dana Cruz', at: '2026-12-28T01:30:00Z' } }), [])
    expect(problem.message).toContain('Dana Cruz')
  })

  it('shows a field’s message beside it, and any other above the buttons', () => {
    const error = new ApiProblem('validation', 400, 'x', { fieldErrors: { message: ['Too long.'], version: ['Missing.'] } })
    expect(classifyClarificationProblem(error, ['message'])).toMatchObject({ fieldErrors: { message: 'Too long.' }, message: 'Missing.' })
  })
})

describe('the banner', () => {
  const banner = (rounds: Parameters<typeof ClarificationBanner>[0]['rounds'], canRevise = true) =>
    renderToStaticMarkup(createElement(ClarificationBanner, { requestId: 21, from: null, rounds, canRevise, onRespond: () => undefined }))

  it('offers the ways to answer to someone who was asked', () => {
    expect(banner([askedOfMe])).toContain('Clarification requested by Dana Cruz')
    expect(banner([askedOfMe])).toContain('Revise Request')
    expect(banner([askedOfMe], false)).not.toContain('Revise Request')
    expect(banner([{ ...askedOfMe, allowedActions: [] }])).not.toContain('Reply')
  })

  it('shows what changed once answered, and nothing for a withdrawn one', () => {
    expect(banner([answered])).toContain('Passport replaced')
    expect(banner([{ ...askedOfMe, status: 'Withdrawn' }])).toBe('')
  })
})

describe('a round, from the question to the answer', () => {
  it('moves through the lists, and never twice with the same key', async () => {
    const { clarifications } = mockClarificationServices([])
    const input = toInput({ reasonCode: 'deployment', message: ' When? ', recipientUserIds: [1], crewUpdate: false }, [])
    expect(input.message).toBe('When?')

    await clarifications.saveDraft(9, input)
    expect((await clarifications.list({ tab: 'clarification' })).items[0].status).toBe('Draft')

    const sent = await clarifications.send(9, { ...input, version: 1 }, 'a')
    expect(await clarifications.send(9, { ...input, version: 1 }, 'a')).toEqual(sent)
    await expect(clarifications.send(9, { ...input, version: 1 }, 'b')).rejects.toMatchObject({ code: 'clarification-open' })
    expect((await clarifications.list({ tab: 'clarification' })).counts).toEqual({ clarification: 1, pendingResponse: 1, revised: 0 })

    await clarifications.respond(9, sent.id, { version: 1, message: 'Friday', attachmentIds: [] }, 'c')
    const revised = await clarifications.list({ tab: 'revised' })
    expect(revised.items[0].request.allowedActions).toContain('approve')
    expect(revised.counts).toEqual({ clarification: 0, pendingResponse: 0, revised: 1 })
    await expect(clarifications.withdraw(9, sent.id, 2, 'd')).rejects.toMatchObject({ code: 'clarification-not-open' })
  })

  it('lists who, why and how long is left', async () => {
    const list = await mockClarificationServices().clarifications.list({ tab: 'clarification' })
    const html = renderToStaticMarkup(createElement(ClarificationsTable, { tab: 'clarification', list, busy: false, onPage: () => undefined, openId: null, onOpen: () => undefined, empty: null }))
    expect(html).toContain('Garcia, Gil')
    expect(html).toContain('Deployment details')
    expect(html).toContain('4h left to answer')
    expect(html).toContain('?from=clarifications')
  })
})
