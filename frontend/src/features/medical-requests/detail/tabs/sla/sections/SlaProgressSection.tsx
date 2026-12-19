import { Timer } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { ProgressMeter } from '../../../../../../components/feedback/ProgressMeter.tsx'
import { dt, formatDays } from '../../../detailText.ts'
import { slaText } from '../slaText.ts'
import type { SlaProgressData, SlaProgressStep } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * SLA Progress: the SLA's time used against its target, then each step's time against its own target. Steps past
 * Results & Clearance are listed too; the SLA itself stops when the results are recorded (R6).
 */
export function SlaProgressSection({ data }: { data: SlaProgressData | null }) {
  return (
    <Panel title={slaText('progress.title')} icon={<Timer size={18} aria-hidden="true" />}>
      {data ? (
        <>
          {data.percent !== null && data.elapsedDays !== null ? (
            // Past the target the bar is full and turns red: the text says how far over (124%), so colour isn't the only cue.
            <div className={`sla-tab__meter${data.percent > 100 ? ' sla-tab__meter--over' : ''}`}>
              <ProgressMeter
                value={Math.min(data.elapsedDays, data.targetWorkingDays)}
                max={data.targetWorkingDays}
                label={slaText('progress.label')}
                text={slaText('progress.used', {
                  elapsed: formatDays(data.elapsedDays),
                  target: data.targetWorkingDays,
                  percent: data.percent,
                })}
              />
            </div>
          ) : (
            <p className="sla-tab__muted">
              {data.steps.some((step) => step.state === 'stopped')
                ? slaText('progress.notApplicable')
                : slaText('progress.notStarted', { target: data.targetWorkingDays })}
            </p>
          )}
          <ol className="sla-tab__steps" aria-label={slaText('progress.stepsLabel')}>
            {data.steps.map((step) => (
              <li key={step.key} className={`sla-tab__step sla-tab__step--${step.state}`}>
                <span className="sla-tab__step-name">{step.name}</span>
                <span className="sla-tab__step-state">{dt(`tracker.state.${step.state}`)}</span>
                <span className="sla-tab__step-time">{stepTime(step)}</span>
              </li>
            ))}
          </ol>
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}

function stepTime(step: SlaProgressStep): string {
  const target = formatDays(step.targetDays)
  if (step.durationDays === null) {
    return slaText('progress.stepTarget', { target })
  }
  const actual = formatDays(step.durationDays)
  return step.state === 'current' ? slaText('progress.stepSoFar', { actual, target }) : slaText('progress.step', { actual, target })
}
