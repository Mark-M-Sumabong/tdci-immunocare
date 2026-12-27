import { hasText } from '../../../../../i18n/i18n.ts'
import { at } from '../../../detail/actions/actionText.ts'
import { insightText } from '../../../detail/tabs/sla/slaText.ts'
import type { DocumentsTabSection, DocumentsTabSectionType, RequestDetail } from '../../../types/requestDetail.ts'
import type { SlaSection, SlaSectionType } from '../../../detail/tabs/sla/types.ts'
import { TRACKING_TABS, type RequestAnalysisItem, type TrackingCardSection, type TrackingTab, type TrackingTabContent } from '../../types.ts'
import { ft } from '../flowText.ts'

/** The tabs this viewer has: Notes & Communication only when the request page has it for them. */
export function trackingTabs(detail: Pick<RequestDetail, 'visibleTabs'>): TrackingTab[] {
  return TRACKING_TABS.filter((tab) => tab !== 'notes-communication' || detail.visibleTabs.includes('notes'))
}

/** The tab the address asks for; the first one for no tab, or one this viewer doesn't have. */
export function tabOf(part: string | null, tabs: readonly TrackingTab[]): TrackingTab {
  return tabs.find((tab) => tab === part) ?? tabs[0]
}

const DOCUMENT_SECTIONS: readonly DocumentsTabSectionType[] = ['requiredDocumentsChecklist', 'uploadedDocuments', 'missingPendingDocuments']
const SLA_SECTIONS: readonly SlaSectionType[] = ['slaSummary', 'slaProgress', 'stepPerformance', 'slaInsights', 'slaCountdown', 'slaRequestPerformance']

/** The sections by who draws them: the Documents tab, the SLA tab, or a card of their own. */
export function sortSections(sections: TrackingTabContent['sections']) {
  const isDocument = (section: { type: string }): section is DocumentsTabSection => (DOCUMENT_SECTIONS as readonly string[]).includes(section.type)
  const isSla = (section: { type: string }): section is SlaSection => (SLA_SECTIONS as readonly string[]).includes(section.type)
  return {
    documents: sections.filter(isDocument),
    sla: sections.filter(isSla),
    cards: sections.filter((section): section is TrackingCardSection => !isDocument(section) && !isSla(section)),
  }
}

/** The cards beside the others, on wide screens. */
const SIDE: readonly TrackingCardSection['type'][] = ['requestTimeline', 'documentStatusList', 'trackingInsight', 'linkedRequests']

export function columnsOf(cards: readonly TrackingCardSection[]) {
  return { main: cards.filter((card) => !SIDE.includes(card.type)), side: cards.filter((card) => SIDE.includes(card.type)) }
}

/** The sentence of an analysis item; empty for one this screen doesn't know yet. */
export function analysisText(item: RequestAnalysisItem): string {
  if (item.source === 'sla') {
    return insightText(item)
  }
  if (!hasText(`medicalRequests.tracking.track.details.analysis.${item.key}`)) {
    return ''
  }
  const { change } = item.params
  return ft(`details.analysis.${item.key}`, { ...item.params, change: change ? at(`kinds.${change}`) : undefined })
}
