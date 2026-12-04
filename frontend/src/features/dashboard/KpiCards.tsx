import {
  CalendarDays,
  ClipboardPlus,
  Plane,
  RefreshCw,
  ShieldCheck,
  TriangleExclamationPoint,
  UsersRound,
  type LucideIcon,
} from 'lucide-react'
import { formatCount, formatOneDecimal, formatShare } from '../../utils/format.ts'
import type { DashboardSummary } from './dashboardSummary.ts'
import './KpiCards.css'

type Tone = 'navy' | 'teal' | 'blue' | 'red' | 'purple' | 'sky' | 'green'

type Trend = {
  change: number
  unit: 'percent' | 'points'
  comparison?: string
}

type Kpi = {
  key: string
  label: string
  value: string
  icon: LucideIcon
  tone: Tone
  /** Small line under the label, e.g. a share of total crew. */
  note?: { text: string; tone: 'positive' | 'negative' | 'neutral' }
  trend?: Trend
}

/** "(78.7%)": the part as a share of the total, or "(—)" when there is no total. */
function shareOfTotal(part: number, total: number): string {
  return `(${formatShare(part, total)})`
}

/** A trend line, or none when there is nothing to compare with yet. */
function trendOf(change: number | null, unit: Trend['unit'], comparison?: string): Trend | undefined {
  return change === null ? undefined : { change, unit, comparison }
}

function buildKpis(summary: DashboardSummary): Kpi[] {
  const { totalCrew } = summary

  return [
    {
      key: 'total-crew',
      label: 'Total Crew',
      value: formatCount(totalCrew),
      icon: UsersRound,
      tone: 'navy',
      trend: trendOf(summary.totalCrewChangePercent, 'percent', 'vs. last month'),
    },
    {
      key: 'medically-ready',
      label: 'Medically Ready',
      value: formatCount(summary.medicallyReady),
      icon: ClipboardPlus,
      tone: 'teal',
      note: { text: shareOfTotal(summary.medicallyReady, totalCrew), tone: 'positive' },
    },
    {
      key: 'in-process',
      label: 'In Process',
      value: formatCount(summary.inProcess),
      icon: RefreshCw,
      tone: 'blue',
      note: { text: shareOfTotal(summary.inProcess, totalCrew), tone: 'neutral' },
    },
    {
      key: 'for-action',
      label: 'For Action',
      value: formatCount(summary.forAction),
      icon: TriangleExclamationPoint,
      tone: 'red',
      note: { text: shareOfTotal(summary.forAction, totalCrew), tone: 'negative' },
    },
    {
      key: 'appointments-today',
      label: 'Appointments Today',
      value: formatCount(summary.appointmentsToday),
      icon: CalendarDays,
      tone: 'purple',
    },
    {
      key: 'ready-for-deployment',
      label: 'Ready for Deployment',
      value: formatCount(summary.readyForDeployment),
      icon: Plane,
      tone: 'sky',
    },
    {
      key: 'medical-compliance',
      label: 'Medical Compliance',
      value: `${formatOneDecimal(summary.medicalCompliancePercent)}%`,
      icon: ShieldCheck,
      tone: 'green',
      trend: trendOf(summary.medicalComplianceChangePoints, 'points'),
    },
  ]
}

function TrendLine({ trend }: { trend: Trend }) {
  const direction = trend.change > 0 ? 'up' : trend.change < 0 ? 'down' : 'flat'
  const sign = trend.change > 0 ? '+' : trend.change < 0 ? '−' : ''
  const unit = trend.unit === 'percent' ? '%' : ' pp'
  const arrow = { up: '▲', down: '▼', flat: '■' }[direction]
  const spoken = { up: 'Up', down: 'Down', flat: 'No change,' }[direction]

  return (
    <span className={`kpi__trend kpi__trend--${direction}`}>
      <span aria-hidden="true">{arrow}</span>
      <span className="visually-hidden">{spoken}</span> {sign}
      {formatOneDecimal(Math.abs(trend.change))}
      {unit}
      {trend.comparison && ` ${trend.comparison}`}
    </span>
  )
}

type KpiCardsProps = {
  summary: DashboardSummary
  className?: string
}

/** The row of summary cards at the top of the dashboard. */
export function KpiCards({ summary, className }: KpiCardsProps) {
  return (
    <section className={`kpis${className ? ` ${className}` : ''}`} aria-label="Summary KPIs">
      <ul className="kpis__list">
        {buildKpis(summary).map((kpi) => {
          const Icon = kpi.icon
          return (
            <li key={kpi.key} className={`kpi kpi--${kpi.tone}`}>
              <Icon className="kpi__icon" size={30} strokeWidth={1.75} aria-hidden="true" />
              <div className="kpi__text">
                <p className="kpi__value">{kpi.value}</p>
                <p className="kpi__label">{kpi.label}</p>
                {kpi.note && <p className={`kpi__note kpi__note--${kpi.note.tone}`}>{kpi.note.text}</p>}
                {kpi.trend && (
                  <p className="kpi__note">
                    <TrendLine trend={kpi.trend} />
                  </p>
                )}
              </div>
            </li>
          )
        })}
      </ul>
    </section>
  )
}
