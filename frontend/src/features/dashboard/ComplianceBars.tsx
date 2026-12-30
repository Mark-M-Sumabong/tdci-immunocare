import { BadgeCheck, ChevronRight } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatOneDecimal } from '../../utils/format.ts'
import type { ComplianceRate } from './complianceRates.ts'
import './ComplianceBars.css'

type ComplianceBarsProps = {
  rates: ComplianceRate[]
  /** Opens the certificates; without it (no access to that page) there is no View Details. */
  onViewDetails?: () => void
  className?: string
}

/** "PEME & Certificate Compliance": one progress bar per certificate type that someone needs. */
export function ComplianceBars({ rates, onViewDetails, className }: ComplianceBarsProps) {
  return (
    <Panel
      title="PEME & Certificate Compliance"
      icon={<BadgeCheck size={18} aria-hidden="true" />}
      className={`panel--center-body${className ? ` ${className}` : ''}`}
    >
      {rates.length === 0 ? <p className="compliance__empty">No certificates are required yet.</p> : null}
      <ul className="compliance">
        {rates.map((rate) => {
          const percent = Math.min(Math.max(rate.percent, 0), 100)
          return (
            <li key={rate.key} className={`compliance__row compliance__row--${rate.key}`}>
              <span className="compliance__label">{rate.label}</span>
              <span className="compliance__bar" aria-hidden="true">
                <span className="compliance__fill" style={{ width: `${percent}%` }} />
              </span>
              <span className="compliance__value">{formatOneDecimal(percent)}%</span>
            </li>
          )
        })}
      </ul>

      {/* In the footer, not the header: the card is narrow and the title is long. */}
      {onViewDetails && (
        <div className="panel-footer">
          <button type="button" className="panel-link" onClick={onViewDetails}>
            View Details
            <ChevronRight size={14} aria-hidden="true" />
          </button>
        </div>
      )}
    </Panel>
  )
}
