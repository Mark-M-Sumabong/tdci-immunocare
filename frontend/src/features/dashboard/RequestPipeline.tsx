import {
  CalendarCheck,
  ChevronRight,
  CircleCheck,
  FilePen,
  FlaskConical,
  Search,
  Workflow,
  type LucideIcon,
} from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatCount } from '../../utils/format.ts'
import type { RequestPipeline as RequestPipelineData } from './pipelineCounts.ts'
import './RequestPipeline.css'

type Stage = {
  key: keyof RequestPipelineData
  label: string
  /** Who acts at this stage, or what happens. */
  owner: string
  icon: LucideIcon
}

/** Workflow stages, in order. */
const stages: Stage[] = [
  { key: 'requested', label: 'Request', owner: 'HR / Crewing', icon: FilePen },
  { key: 'scheduled', label: 'Scheduled', owner: 'Clinic', icon: CalendarCheck },
  { key: 'inProgress', label: 'In Progress', owner: 'Tests / Results', icon: FlaskConical },
  { key: 'forReview', label: 'For Review', owner: 'HR / Medical', icon: Search },
  { key: 'completed', label: 'Completed', owner: '& Cleared', icon: CircleCheck },
]

type RequestPipelineProps = {
  pipeline: RequestPipelineData
  /** Opens the requests behind the counts; without it (no access to that page) there is no View Details. */
  onViewDetails?: () => void
  className?: string
}

/** "Medical Request Pipeline": request counts at each workflow stage, drawn as arrows. */
export function RequestPipeline({ pipeline, onViewDetails, className }: RequestPipelineProps) {
  return (
    <Panel
      title="Medical Request Pipeline"
      icon={<Workflow size={18} aria-hidden="true" />}
      className={`panel--center-body${className ? ` ${className}` : ''}`}
      action={
        onViewDetails ? (
          <button type="button" className="panel-link" onClick={onViewDetails}>
            View Details
            <ChevronRight size={14} aria-hidden="true" />
          </button>
        ) : undefined
      }
    >
      <div className="pipeline">
        <ol className="pipeline__stages">
          {stages.map((stage) => {
            const Icon = stage.icon
            return (
              <li key={stage.key} className={`pipeline__stage pipeline__stage--${stage.key}`}>
                <Icon className="pipeline__icon" size={22} strokeWidth={1.75} aria-hidden="true" />
                <span className="pipeline__label">{stage.label}</span>
                <span className="pipeline__owner">{stage.owner}</span>
                <span className="pipeline__count">{formatCount(pipeline[stage.key])}</span>
              </li>
            )
          })}
        </ol>
      </div>
    </Panel>
  )
}
