import { ChartColumn, ChartLine, Coins, Hospital, ShieldCheck, Timer } from 'lucide-react'
import { useEffect, useState } from 'react'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, onAddressChange, readRoute } from '../../routes/appRoute.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { ClinicsReport } from './ClinicsReport.tsx'
import { CostReport } from './CostReport.tsx'
import { PerformanceReport } from './PerformanceReport.tsx'
import { ReadinessReport } from './ReadinessReport.tsx'
import { ReportFilterBar } from './ReportFilterBar.tsx'
import { monthsOf, readReportQuery, writeReportQuery, type ReportQuery } from './reportQuery.ts'
import { ReportSection } from './ReportSection.tsx'
import { monthsText, rt } from './reportText.ts'
import { ReportTiles } from './ReportTiles.tsx'
import { apiReportServices, type ReportServices } from './services/index.ts'
import type { ReportOptions } from './types.ts'
import { VolumeReport } from './VolumeReport.tsx'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import './ReportsPage.css'

/**
 * `/reports`: totals over time, never one person (docs/architecture/reports-analytics.md). The filters live in the
 * address. The choices load first: they hold the company's month and the sections the user may see.
 */
export function ReportsPage({ services = apiReportServices }: { services?: ReportServices }) {
  const options = useKept('options', (signal) => services.options(signal))
  return (
    <div className="hub reports">
      <PageHeader title={rt('title')} icon={<ChartColumn size={24} aria-hidden="true" />} />
      <p className="hub__subtitle">{rt('subtitle')}</p>
      {options.error ? (
        <InfoCallout tone="danger" title={rt('loadFailed')}>
          <p>{options.error}</p>
          <button type="button" className="button button--small" onClick={options.retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : options.value ? (
        <Reports options={options.value} services={services} />
      ) : (
        <p role="status">{rt('loading')}</p>
      )}
    </div>
  )
}

function Reports({ options, services }: { options: ReportOptions; services: ReportServices }) {
  const [query, setQuery] = useState<ReportQuery>(() => readReportQuery(window.location.search))

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writeReportQuery(query)
    window.history.replaceState(null, '', `${appPaths.reports}${search ? `?${search}` : ''}`)
  }, [query])

  // A link to this page while it is open, e.g. its own menu item.
  useEffect(
    () =>
      onAddressChange(() => {
        if (readRoute().kind === 'reports') {
          setQuery(readReportQuery(window.location.search))
        }
      }),
    [],
  )

  const months = monthsOf(query, options.thisMonth)
  const purpose = query.purposeId ?? undefined
  // A clinic in a shared link means nothing to somebody who may not compare clinics.
  const clinic = options.clinics ? (query.clinicId ?? undefined) : undefined
  const asked = { ...months, purpose, clinic }
  const key = JSON.stringify(asked)
  const volume = useKept(key, (signal) => services.volume(asked, signal))
  // Not asked for without the right to see them: that would be refused, and logged as such.
  const [maySeePerformance, mayCompareClinics, maySeeCost] = ['performance', 'clinics', 'cost'].map((section) => options.sections.includes(section))
  const performance = useKept(key, async (signal) => (maySeePerformance ? services.performance(asked, signal) : null))
  const clinics = useKept(key, async (signal) => (mayCompareClinics ? services.clinics(asked, signal) : null))
  const cost = useKept(key, async (signal) => (maySeeCost ? services.cost(asked, signal) : null))
  const readiness = useKept(JSON.stringify(months), (signal) => services.readiness(months, signal))
  const fileOf = (section: string) => (table: string) => services.file(section, table, section === 'readiness' ? months : asked)
  const { previousFrom, previousTo } = (volume.value ?? readiness.value)?.period ?? {}

  return (
    <>
      <ReportFilterBar
        query={query}
        options={options}
        onChange={(patch) => setQuery((current) => ({ ...current, ...patch }))}
        onReset={() => setQuery(readReportQuery(''))}
      />
      <p className="hub__muted reports__shown" role="status">
        {rt('filters.shown', { months: monthsText(months) })}{' '}
        {months.to === options.thisMonth
          ? rt('filters.notCompared')
          : previousFrom && previousTo && !volume.busy
            ? rt('filters.compared', { months: monthsText({ from: previousFrom, to: previousTo }) })
            : null}
      </p>
      <ReportTiles
        volume={volume.value}
        readiness={readiness.value}
        performance={maySeePerformance ? performance.value : undefined}
        cost={maySeeCost ? cost.value : undefined}
        busy={[volume, readiness, performance, cost].some((report) => report.busy)}
      />
      <div className="reports__sections">
        <ReportSection id="volume" icon={<ChartLine size={18} aria-hidden="true" />} report={volume} file={fileOf('volume')}>
          {(value, onExport) => <VolumeReport volume={value} onExport={onExport} />}
        </ReportSection>
        {maySeePerformance ? (
          <ReportSection id="performance" icon={<Timer size={18} aria-hidden="true" />} report={performance} file={fileOf('performance')}>
            {(value, onExport) => value && <PerformanceReport performance={value} onExport={onExport} />}
          </ReportSection>
        ) : null}
        {mayCompareClinics ? (
          <ReportSection id="clinics" icon={<Hospital size={18} aria-hidden="true" />} report={clinics} file={fileOf('clinics')}>
            {(value, onExport) => value && <ClinicsReport clinics={value} onExport={onExport} />}
          </ReportSection>
        ) : null}
        {maySeeCost ? (
          <ReportSection id="cost" icon={<Coins size={18} aria-hidden="true" />} report={cost} file={fileOf('cost')}>
            {(value, onExport) => value && <CostReport cost={value} onExport={onExport} />}
          </ReportSection>
        ) : null}
        <ReportSection id="readiness" icon={<ShieldCheck size={18} aria-hidden="true" />} report={readiness} file={fileOf('readiness')}>
          {(value, onExport) => <ReadinessReport readiness={value} onExport={onExport} filtered={purpose !== undefined || clinic !== undefined} />}
        </ReportSection>
      </div>
    </>
  )
}
