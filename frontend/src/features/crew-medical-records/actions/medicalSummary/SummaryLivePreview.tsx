import { Eye } from 'lucide-react'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { codeText, COMPLIANCE_TONES, vesselText } from '../../hub/recordsText.ts'
import { SECTION_ICONS } from './sectionIcons.ts'
import { SummaryInsights } from './SummaryInsights.tsx'
import { dateText, readyText, readyTone, st } from './summaryText.ts'
import type { SummaryPreview, SummarySection } from './types.ts'

/** The key details as the summary would have them now. Nothing of it is saved. */
export function SummaryLivePreview({ preview, sections, busy }: { preview: SummaryPreview; sections: readonly SummarySection[]; busy: boolean }) {
  const { crew, content } = preview
  return (
    <Panel title={st('preview.title')} icon={<Eye size={18} aria-hidden="true" />} className="summary-setup__preview">
      <div aria-busy={busy}>
        <KeyValueList
          rows={[
            { id: 'crewId', label: st('crewIdLabel'), value: crew.employeeNumber },
            { id: 'assignment', label: st('assignment'), value: vesselText(crew.vessel) },
            { id: 'position', label: st('position'), value: crew.rank },
            { id: 'valid', label: st('preview.valid'), value: preview.validCertificates },
            ...(preview.clinical ? [{ id: 'exam', label: st('preview.latestExam'), value: dateText(preview.latestExam) }] : []),
            { id: 'next', label: st('nextExpiry'), value: dateText(crew.nextExpiry) },
            { id: 'compliance', label: st('compliance'), value: <StatusBadge label={codeText('compliance', crew.compliance)} tone={COMPLIANCE_TONES[crew.compliance] ?? 'neutral'} /> },
            { id: 'readiness', label: st('preview.readiness'), value: <StatusBadge label={readyText(crew.readiness)} tone={readyTone(crew.readiness)} /> },
          ]}
        />
        <h3 className="summary-report__heading">{st('preview.sections')}</h3>
        {sections.length === 0 ? (
          <p className="hub__muted">{st('preview.noSections')}</p>
        ) : (
          <ul className="summary-setup__thumbnails">
            {sections.map((section) => {
              const Icon = SECTION_ICONS[section]
              return (
                <li key={section}>
                  <Icon size={16} aria-hidden="true" />
                  {codeText('actions.summary.sections', section)}
                </li>
              )
            })}
          </ul>
        )}
        <h3 className="summary-report__heading">{st('preview.insights')}</h3>
        <SummaryInsights insights={content.insights ?? []} />
      </div>
    </Panel>
  )
}
