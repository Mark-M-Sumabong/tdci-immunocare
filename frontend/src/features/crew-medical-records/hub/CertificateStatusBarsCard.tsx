import { FileCheck2 } from 'lucide-react'
import { HorizontalBarList } from '../../../components/data/HorizontalBarList.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatCount } from '../../../utils/format.ts'
import type { CertificateBar } from '../types.ts'
import { ht, percentText } from './recordsText.ts'

/** Per certificate type, who has a valid one out of who needs it. A type nobody needs has no percentage. */
export function CertificateStatusBarsCard({ certificates }: { certificates: readonly CertificateBar[] }) {
  return (
    <Panel title={ht('bars.title')} icon={<FileCheck2 size={18} aria-hidden="true" />}>
      <p className="hub__muted records__intro">{ht('bars.intro')}</p>
      <HorizontalBarList
        label={ht('bars.title')}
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
