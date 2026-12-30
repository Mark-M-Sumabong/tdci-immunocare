import { CalendarDays, CircleAlert, LoaderCircle, RefreshCw, SlidersHorizontal } from 'lucide-react'
import type { DashboardData } from '../api/dashboard.ts'
import { AiInsights } from '../features/dashboard/AiInsights.tsx'
import { ComplianceBars } from '../features/dashboard/ComplianceBars.tsx'
import { CrewAttention } from '../features/dashboard/CrewAttention.tsx'
import { KpiCards } from '../features/dashboard/KpiCards.tsx'
import { QuickAccess } from '../features/dashboard/QuickAccess.tsx'
import { ReadinessDonut } from '../features/dashboard/ReadinessDonut.tsx'
import { ReadinessTrend } from '../features/dashboard/ReadinessTrend.tsx'
import { RequestPipeline } from '../features/dashboard/RequestPipeline.tsx'
import { RequestTypes } from '../features/dashboard/RequestTypes.tsx'
import { TurnaroundTime } from '../features/dashboard/TurnaroundTime.tsx'
import { UpcomingAppointments } from '../features/dashboard/UpcomingAppointments.tsx'
import { useDashboard } from '../features/dashboard/useDashboard.ts'
import { formatDate, formatTimestampTime } from '../utils/format.ts'
import './DashboardPage.css'

type DashboardPageProps = {
  /** Opens another page by its navigation key (used by Quick Access). */
  onNavigate: (key: string) => void
  /** Opens Workforce Readiness at Needs Attention; missing without access to it. */
  onViewAttention?: () => void
  /** Opens PEME & Certificates; missing without access to it. */
  onViewCertificates?: () => void
  /** See QuickAccess: asks the Quick Access bar to scroll into view. */
  quickAccessRequest: number
}

type DashboardWidgetsProps = { data: DashboardData } & Pick<DashboardPageProps, 'onViewAttention' | 'onViewCertificates'>

/** The widgets, all fed from one API response. */
function DashboardWidgets({ data, onViewAttention, onViewCertificates }: DashboardWidgetsProps) {
  return (
    <>
      <KpiCards summary={data.summary} className="area-kpis" />

      <ReadinessDonut summary={data.summary} className="area-readiness" />
      <RequestPipeline pipeline={data.pipeline} className="area-pipeline" />
      <AiInsights insights={data.insights} className="area-insights" />

      <UpcomingAppointments day={data.appointments} className="area-appointments" />
      <CrewAttention attention={data.attention} onViewAll={onViewAttention} className="area-attention" />
      <ComplianceBars rates={data.compliance} onViewDetails={onViewCertificates} className="area-compliance" />

      <ReadinessTrend points={data.readinessTrend} className="area-trend" />
      <TurnaroundTime tat={data.turnaround} className="area-tat" />
      <RequestTypes types={data.requestTypes} className="area-types" />
    </>
  )
}

export function DashboardPage({ onNavigate, onViewAttention, onViewCertificates, quickAccessRequest }: DashboardPageProps) {
  const { state, refresh } = useDashboard()
  const data = state.kind === 'ready' ? state.data : null
  const busy = state.kind === 'loading' || (state.kind === 'ready' && state.refreshing)

  return (
    <div className="dashboard">
      <div className="page-header">
        <div>
          <h1 className="page-header__title">ImmunoCare Dashboard</h1>
          <p className="page-header__subtitle">
            End-to-End Medical Management for Crew Readiness, Compliance, and Safe Deployment
          </p>
        </div>
        <div className="page-header__tools">
          {data && (
            <span className="page-header__updated" title="When these figures were calculated">
              Updated {formatTimestampTime(data.generatedAt)}
            </span>
          )}
          <button type="button" className="date-range" title="Choosing another date range is not available yet">
            <CalendarDays size={16} aria-hidden="true" />
            {data ? `${formatDate(data.period.from)} – ${formatDate(data.period.to)}` : 'Year to date'}
          </button>
          <button
            type="button"
            className="tool-button"
            aria-label={busy ? 'Refreshing dashboard' : 'Refresh dashboard'}
            title="Refresh"
            onClick={refresh}
            disabled={busy}
          >
            <RefreshCw size={16} className={busy ? 'spin' : undefined} aria-hidden="true" />
          </button>
          <button type="button" className="tool-button" aria-label="Filter dashboard" title="Filters are not available yet">
            <SlidersHorizontal size={16} aria-hidden="true" />
          </button>
        </div>
      </div>

      {state.kind === 'ready' && state.refreshError && (
        <div className="dashboard-alert" role="alert">
          <CircleAlert size={16} aria-hidden="true" />
          <span>
            Could not refresh. Showing figures from {formatTimestampTime(state.data.generatedAt)}.{' '}
            {state.refreshError}
          </span>
          <button type="button" className="dashboard-alert__retry" onClick={refresh}>
            Try again
          </button>
        </div>
      )}

      <div className="dashboard-grid" aria-busy={busy}>
        {state.kind === 'loading' && (
          <div className="dashboard-status area-full" role="status">
            <LoaderCircle size={28} className="spin" aria-hidden="true" />
            <p>Loading dashboard…</p>
          </div>
        )}

        {state.kind === 'error' && (
          <div className="dashboard-status dashboard-status--error area-full" role="alert">
            <CircleAlert size={28} aria-hidden="true" />
            <p className="dashboard-status__title">The dashboard could not be loaded.</p>
            <p>{state.message}</p>
            <button type="button" className="dashboard-status__retry" onClick={refresh}>
              <RefreshCw size={14} aria-hidden="true" />
              Try again
            </button>
          </div>
        )}

        {data && <DashboardWidgets data={data} onViewAttention={onViewAttention} onViewCertificates={onViewCertificates} />}

        <QuickAccess onNavigate={onNavigate} focusRequest={quickAccessRequest} className="area-quick" />
      </div>
    </div>
  )
}
