import { ChartColumn, ChartLine, ShieldCheck } from 'lucide-react'
import { useEffect, useState } from 'react'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, onAddressChange, readRoute } from '../../routes/appRoute.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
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
  const volumeQuery = { ...months, purpose, clinic }
  const volume = useKept(JSON.stringify(volumeQuery), (signal) => services.volume(volumeQuery, signal))
  const readiness = useKept(JSON.stringify(months), (signal) => services.readiness(months, signal))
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
      <ReportTiles volume={volume.value} readiness={readiness.value} busy={volume.busy || readiness.busy} />
      <div className="reports__sections">
        <ReportSection id="volume" icon={<ChartLine size={18} aria-hidden="true" />} report={volume}>
          {(value) => <VolumeReport volume={value} />}
        </ReportSection>
        <ReportSection id="readiness" icon={<ShieldCheck size={18} aria-hidden="true" />} report={readiness}>
          {(value) => <ReadinessReport readiness={value} filtered={purpose !== undefined || clinic !== undefined} />}
        </ReportSection>
      </div>
    </>
  )
}
