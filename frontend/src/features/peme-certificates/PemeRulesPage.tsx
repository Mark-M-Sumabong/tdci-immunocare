import { CalendarCheck, ListChecks, SlidersHorizontal } from 'lucide-react'
import { useSession } from '../../auth/sessionContext.ts'
import { DataTable } from '../../components/data/DataTable.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { Panel } from '../../components/Panel.tsx'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { counted, pt } from './certificateText.ts'
import { PemeHeader } from './PemeHeader.tsx'
import { conditionText, longestText, neededText, validityText } from './rulesText.ts'
import { apiCertificateServices, type CertificateServices } from './services/index.ts'
import type { CertificateRules } from './types.ts'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../workforce-readiness/WorkforceReadinessPage.css'
import './CertificatesPage.css'

/** `/peme-certificates/rules`: what the company's certificates are checked against, to review. Read only (Q5). */
export function PemeRulesPage({ services = apiCertificateServices }: { services?: Pick<CertificateServices, 'rules'> }) {
  const { user } = useSession()
  const { value, error, retry } = useKept('rules', (signal) => services.rules(signal))
  return (
    <div className="hub workforce peme">
      <PemeHeader active="rules" permissions={user.permissions} />
      {error ? (
        <InfoCallout tone="danger" title={pt('rules.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {pt('retry')}
          </button>
        </InfoCallout>
      ) : value ? (
        <RulesView rules={value} />
      ) : (
        <p role="status">{pt('rules.loading')}</p>
      )}
    </div>
  )
}

export function RulesView({ rules }: { rules: CertificateRules }) {
  const column = (id: string) => ({ id, header: pt(`rules.columns.${id}`) })
  return (
    <div className="peme__rules">
      <InfoCallout tone="info">
        <p>{pt('rules.readOnly')}</p>
      </InfoCallout>
      <Panel title={pt('rules.types')} icon={<ListChecks size={18} aria-hidden="true" />}>
        <DataTable
          caption={pt('rules.types')}
          rows={rules.types}
          rowKey={({ type }) => type}
          columns={[
            { ...column('certificate'), primary: true, cell: ({ name }) => name },
            {
              ...column('needed'),
              cell: ({ requirements }) =>
                requirements.length === 0 ? (
                  <span className="hub__muted">{pt('rules.never')}</span>
                ) : (
                  <ul className="peme__requirements">
                    {requirements.map((requirement, index) => (
                      // The rules are only ever shown whole, as sent.
                      <li key={index}>
                        <span>{neededText(requirement)}</span>
                        {requirement.conditions.map((condition) => (
                          <span key={condition.input + condition.op}>{conditionText(condition)}</span>
                        ))}
                        <span className="hub__muted">{pt(requirement.critical ? 'rules.critical' : 'rules.supporting')}</span>
                      </li>
                    ))}
                  </ul>
                ),
            },
            { ...column('validity'), cell: ({ validity }) => (validity ? validityText(validity) : pt('rules.byClearance')) },
            { ...column('longest'), cell: ({ validity }) => (validity ? longestText(validity) : pt('rules.byClearance')) },
            { ...column('expiry'), cell: ({ needsExpiry }) => pt(needsExpiry ? 'rules.yes' : 'rules.no') },
          ]}
        />
      </Panel>
      <div className="workforce__cards">
        <Panel title={pt('rules.clearance')} icon={<CalendarCheck size={18} aria-hidden="true" />}>
          <p className="hub__muted workforce__intro">{pt('rules.clearanceIntro')}</p>
          <DataTable
            caption={pt('rules.clearance')}
            rows={rules.clearanceValidity}
            rowKey={({ purpose }) => purpose ?? ''}
            columns={[
              { ...column('purpose'), primary: true, cell: ({ purpose }) => purpose ?? pt('rules.anyPurpose') },
              { ...column('validity'), cell: ({ validity }) => validityText(validity) },
              { ...column('longest'), cell: ({ validity }) => longestText(validity) },
            ]}
          />
        </Panel>
        <Panel title={pt('rules.limits')} icon={<SlidersHorizontal size={18} aria-hidden="true" />}>
          <dl className="peme__limits">
            {(['expiringDays', 'renewWithinDays', 'marginDays'] as const).map((key) => (
              <div key={key}>
                <dt>{pt(`rules.${key}`)}</dt>
                <dd>{counted('rules.days', rules[key])}</dd>
              </div>
            ))}
            <div>
              <dt>{pt('rules.targetPercent')}</dt>
              <dd>{rules.targetPercent}%</dd>
            </div>
          </dl>
        </Panel>
      </div>
    </div>
  )
}
