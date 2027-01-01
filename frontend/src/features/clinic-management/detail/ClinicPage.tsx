import { Hospital } from 'lucide-react'
import { useState } from 'react'
import { hasPermission, Permission } from '../../../auth/permissions.ts'
import { useSession } from '../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { RoutedTabs } from '../../../components/navigation/RoutedTabs.tsx'
import { appPaths, CLINIC_TABS, navigate, type ClinicTab } from '../../../routes/appRoute.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { codeText, ct, STATUS_TONES } from '../clinicText.ts'
import { apiClinicServices, type ClinicServices } from '../services/index.ts'
import { AppointmentsTab } from './AppointmentsTab.tsx'
import { ContractsTab } from './ContractsTab.tsx'
import { OverviewTab } from './OverviewTab.tsx'
import { PricesTab } from './PricesTab.tsx'
import { ScheduleTab } from './ScheduleTab.tsx'
import '../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../../workforce-readiness/WorkforceReadinessPage.css'
import '../ClinicsPage.css'
import './ClinicPage.css'

type ClinicPageProps = {
  clinicId: number
  tab: ClinicTab
  /** Only the appointments that don't fit. */
  affected: boolean
  services?: ClinicServices
}

/** `/clinics/{id}`: one clinic, with editing for those who may (clinic-management.md, section 5.2). Every rule is the server's. */
export function ClinicPage({ clinicId, tab, affected, services = apiClinicServices }: ClinicPageProps) {
  const { user } = useSession()
  /** Goes up to load the clinic again. */
  const [round, setRound] = useState(0)
  const [saved, setSaved] = useState<string | null>(null)
  const { value: detail, busy, error, retry } = useKept(`clinic ${round}`, (signal) => services.clinic(clinicId, signal))
  const reload = () => setRound((current) => current + 1)
  const canSeeCosts = hasPermission(user.permissions, Permission.MedicalRequestsViewCost)
  const title = detail?.clinic.name ?? ct('panel.title')
  // Nothing is edited while a newer clinic is on its way: the change would be refused.
  const editing = {
    canManage: hasPermission(user.permissions, Permission.ClinicsManage),
    busy,
    service: services,
    onSaved: (message: string) => {
      setSaved(message)
      reload()
    },
    onOutdated: () => {
      setSaved(null)
      reload()
    },
  }
  return (
    <div className="workforce clinics clinic">
      <PageHeader
        title={title}
        icon={<Hospital size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'clinics', label: ct('title'), href: appPaths.clinics },
          { id: 'clinic', label: title },
        ]}
        breadcrumbLabel={ct('page.breadcrumb')}
        onNavigate={navigate}
        meta={
          detail ? (
            <>
              <span className="hub__muted">{detail.clinic.city}</span>
              <StatusBadge label={codeText('status', detail.clinic.status)} tone={STATUS_TONES[detail.clinic.status] ?? 'neutral'} />
            </>
          ) : undefined
        }
      />
      <div role="status">
        {saved ? (
          <InfoCallout tone="success" className="clinics__added">
            <p>{saved}</p>
          </InfoCallout>
        ) : null}
      </div>
      {error ? (
        <InfoCallout tone="danger" title={ct('page.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {ct('retry')}
          </button>
        </InfoCallout>
      ) : !detail ? (
        <p role="status">{ct('panel.loading')}</p>
      ) : (
        <>
          <RoutedTabs
            label={ct('page.tabs')}
            activeId={tab}
            tabs={CLINIC_TABS.filter((id) => id !== 'prices' || canSeeCosts).map((id) => ({ id, label: ct(`page.tab.${id}`), href: appPaths.clinic(clinicId, id) }))}
            onNavigate={(href) => {
              setSaved(null)
              navigate(href)
            }}
          />
          {tab === 'schedule' ? (
            <ScheduleTab detail={detail} {...editing} />
          ) : tab === 'appointments' ? (
            <AppointmentsTab detail={detail} affected={affected} service={services} />
          ) : tab === 'contracts' ? (
            <ContractsTab detail={detail} {...editing} />
          ) : tab === 'prices' ? (
            canSeeCosts ? (
              <PricesTab detail={detail} {...editing} />
            ) : (
              <InfoCallout className="clinic__no-prices">
                <p>{ct('prices.noAccess')}</p>
              </InfoCallout>
            )
          ) : (
            <OverviewTab detail={detail} {...editing} />
          )}
        </>
      )}
    </div>
  )
}
