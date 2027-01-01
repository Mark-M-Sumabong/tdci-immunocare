import { FileCheck2 } from 'lucide-react'
import { HorizontalBarList } from '../../../components/data/HorizontalBarList.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatCount } from '../../../utils/format.ts'
import { ht, percentText } from '../hub/recordsText.ts'
import { ct } from './complianceText.ts'
import type { ComplianceReport } from './types.ts'

/** Medical record types only: the company's other certificates aren't in this module. */
export function CertificateStatusBars({ certificates }: { certificates: ComplianceReport['certificates'] }) {
  return (
    <Panel title={ct('bars.title')} icon={<FileCheck2 size={18} aria-hidden="true" />}>
      <p className="hub__muted records__intro">{ct('bars.intro')}</p>
      {certificates.length === 0 ? <p className="hub__note">{ct('bars.empty')}</p> : null}
      <HorizontalBarList
        label={ct('bars.title')}
        bars={certificates.map((bar) => ({
          id: bar.typeCode,
          label: bar.typeName,
          percent: bar.percent,
          value: bar.percent === null ? ht('bars.notRequired') : percentText(bar.percent),
          detail: bar.percent === null ? undefined : ht('bars.value', { valid: formatCount(bar.valid), needed: formatCount(bar.needed) }),
        }))}
      />
    </Panel>
  )
}
