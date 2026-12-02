import { CalendarDays, RefreshCw, SlidersHorizontal } from 'lucide-react'
import { ActiveCases } from '../features/dashboard/ActiveCases.tsx'
import { AiInsights } from '../features/dashboard/AiInsights.tsx'
import { sampleAppointmentDay } from '../features/dashboard/appointmentSchedule.ts'
import { sampleActiveCases } from '../features/dashboard/casesForAction.ts'
import { ComplianceBars } from '../features/dashboard/ComplianceBars.tsx'
import { sampleComplianceRates } from '../features/dashboard/complianceRates.ts'
import { sampleDashboardInsights } from '../features/dashboard/dashboardInsights.ts'
import { sampleDashboardSummary } from '../features/dashboard/dashboardSummary.ts'
import { KpiCards } from '../features/dashboard/KpiCards.tsx'
import { QuickAccess } from '../features/dashboard/QuickAccess.tsx'
import { ReadinessDonut } from '../features/dashboard/ReadinessDonut.tsx'
import { ReadinessTrend } from '../features/dashboard/ReadinessTrend.tsx'
import { RequestPipeline } from '../features/dashboard/RequestPipeline.tsx'
import { RequestTypes } from '../features/dashboard/RequestTypes.tsx'
import { sampleRequestPipeline } from '../features/dashboard/pipelineCounts.ts'
import { sampleRequestTypeCounts } from '../features/dashboard/requestTypeCounts.ts'
import { sampleTurnaround } from '../features/dashboard/tatSummary.ts'
import { sampleReadinessTrend } from '../features/dashboard/trendPoints.ts'
import { TurnaroundTime } from '../features/dashboard/TurnaroundTime.tsx'
import { UpcomingAppointments } from '../features/dashboard/UpcomingAppointments.tsx'
import './DashboardPage.css'

type DashboardPageProps = {
  /** Opens another page by its navigation key (used by Quick Access). */
  onNavigate: (key: string) => void
  /** See QuickAccess: asks the Quick Access bar to scroll into view. */
  quickAccessRequest: number
}

export function DashboardPage({ onNavigate, quickAccessRequest }: DashboardPageProps) {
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
          <button type="button" className="date-range">
            <CalendarDays size={16} aria-hidden="true" />
            Jan 1, 2026 – Jun 25, 2026
          </button>
          <button type="button" className="tool-button" aria-label="Refresh dashboard">
            <RefreshCw size={16} aria-hidden="true" />
          </button>
          <button type="button" className="tool-button" aria-label="Filter dashboard">
            <SlidersHorizontal size={16} aria-hidden="true" />
          </button>
        </div>
      </div>

      <div className="dashboard-grid">
        <KpiCards summary={sampleDashboardSummary} className="area-kpis" />

        <ReadinessDonut summary={sampleDashboardSummary} className="area-readiness" />
        <RequestPipeline pipeline={sampleRequestPipeline} className="area-pipeline" />
        <AiInsights insights={sampleDashboardInsights} className="area-insights" />

        <UpcomingAppointments day={sampleAppointmentDay} className="area-appointments" />
        <ActiveCases
          cases={sampleActiveCases}
          totalCount={sampleDashboardSummary.forAction}
          className="area-cases"
        />
        <ComplianceBars rates={sampleComplianceRates} className="area-compliance" />

        <ReadinessTrend points={sampleReadinessTrend} className="area-trend" />
        <TurnaroundTime tat={sampleTurnaround} className="area-tat" />
        <RequestTypes types={sampleRequestTypeCounts} className="area-types" />

        <QuickAccess onNavigate={onNavigate} focusRequest={quickAccessRequest} className="area-quick" />
      </div>
    </div>
  )
}
