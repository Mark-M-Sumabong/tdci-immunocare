import { Sparkles } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist, type StatusChecklistItem } from '../../../../components/StatusChecklist.tsx'
import { t } from '../../../../i18n/i18n.ts'
import type { ReadinessRuleKey, ReadinessSnapshot } from '../../types/medicalRequest.ts'
import { formatMoment } from '../format.ts'

/** The panel's lines and the rules each one combines (the mockup's order; section 14.9). */
const LINES: readonly { id: string; keys: readonly ReadinessRuleKey[] }[] = [
  { id: 'details', keys: ['request-details', 'service-coverage', 'clinic-schedule'] },
  { id: 'clinic', keys: ['clinic-active'] },
  { id: 'company', keys: ['company-requirements'] },
  { id: 'schedule', keys: ['slot-available'] },
  { id: 'documents', keys: ['required-documents'] },
]

/**
 * "AI Assist – Request Insights" on the submitted page: the readiness **as stored at submission** (a snapshot, never
 * checked again), so it shows why the request could be submitted. TODO(compliance-rules): "company policy" is the
 * company's own package and coverage rules; there is no STCW data.
 */
export function RequestInsightsPanel({ snapshot }: { snapshot: ReadinessSnapshot | null }) {
  const text = (key: string, options?: Record<string, string | number>) => t(`medicalRequests.create.submit.insights.${key}`, options)

  const items: StatusChecklistItem[] = (snapshot ? LINES : []).flatMap(({ id, keys }) => {
    const rules = snapshot?.rules.filter((rule) => keys.includes(rule.key)) ?? []
    if (rules.length === 0) {
      return []
    }
    const documents = rules.find((rule) => rule.key === 'required-documents')
    const label =
      id === 'documents'
        ? documents?.required
          ? text('lines.documents', { attached: documents.attached ?? 0, required: documents.required })
          : text('lines.documentsNone')
        : text(`lines.${id}`)
    return [{ id, label, status: rules.every((rule) => rule.passed) ? 'passed' : 'failed' }]
  })

  return (
    <Panel title={text('title')} icon={<Sparkles size={16} aria-hidden="true" />} className="request-insights">
      {snapshot === null ? (
        <p className="ai-assist__empty">{text('none')}</p>
      ) : (
        <>
          <p className={`submission-readiness__verdict submission-readiness__verdict--${snapshot.ready ? 'ready' : 'not-ready'}`}>
            {snapshot.ready ? text('compliant') : text('notCompliant')}
          </p>
          <StatusChecklist items={items} label={text('title')} statusText={{ passed: text('passed'), failed: text('failed') }} />
          <p className="ai-assist__basis">{text('basis', { time: formatMoment(snapshot.evaluatedAt) })}</p>
        </>
      )}
    </Panel>
  )
}
