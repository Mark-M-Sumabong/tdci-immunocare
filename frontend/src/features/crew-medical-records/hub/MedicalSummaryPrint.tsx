import { formatDate } from '../../../utils/format.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import type { MedicalSummary } from '../types.ts'
import { CertificatesList, ExaminationsList, HistoryList } from './RecordPreviewSections.tsx'
import { codeText, ht, rt, vesselText } from './recordsText.ts'

/** Generate Medical Summary: only on paper, or saved as PDF by the browser. TODO(pdf): a file made on the server. */
export function MedicalSummaryPrint({ summary }: { summary: MedicalSummary }) {
  const { crew } = summary
  const facts = [
    [ht('table.columns.crewId'), crew.employeeNumber],
    [ht('table.columns.rank'), crew.rank],
    [ht('table.columns.vessel'), vesselText(crew.vessel)],
    [ht('table.columns.status'), codeText('medicalStatus', crew.medicalStatus)],
    [ht('table.columns.compliance'), codeText('compliance', crew.compliance)],
    [ht('table.columns.nextExpiry'), crew.nextExpiry ? formatDate(crew.nextExpiry) : rt('none')],
  ]
  return (
    <article className="print-only records-summary">
      <h1>{ht('summary.title')}</h1>
      <p className="records-summary__name">{crew.name}</p>
      <dl>
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <h2>{ht('summary.certificates')}</h2>
      <CertificatesList certificates={summary.certificates} />
      {summary.clinical ? (
        <>
          <h2>{ht('summary.examinations')}</h2>
          <ExaminationsList tab={summary.examinations} />
          <h2>{ht('summary.history')}</h2>
          <HistoryList tab={summary.history} />
        </>
      ) : (
        <p>{ht('summary.statusOnly')}</p>
      )}
      <footer>{[ht('summary.generated', { time: formatMoment(summary.generatedAt) }), ht('summary.confidential')].join(' · ')}</footer>
    </article>
  )
}
