import { BellRing } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import type { WhatsNextKey } from '../../types/medicalRequest.ts'

/**
 * "What's Next?" on the submitted page: the API's keys (a config, section 14.13) with the browser's texts. It lists
 * what comes up for the request; notifications themselves aren't built yet (TODO(notifications)), so it doesn't
 * promise them.
 */
export function WhatsNextPanel({ items }: { items: readonly WhatsNextKey[] }) {
  return (
    <Panel title={t('medicalRequests.create.submit.whatsNext.title')} icon={<BellRing size={16} aria-hidden="true" />} className="whats-next">
      <p className="ai-assist__basis">{t('medicalRequests.create.submit.whatsNext.intro')}</p>
      <ul className="whats-next__list">
        {items.map((key) => (
          <li key={key}>{t(`medicalRequests.create.submit.whatsNext.items.${key}`)}</li>
        ))}
      </ul>
    </Panel>
  )
}
