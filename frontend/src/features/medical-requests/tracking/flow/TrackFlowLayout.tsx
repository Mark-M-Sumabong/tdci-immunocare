import { Route } from 'lucide-react'
import type { ReactNode } from 'react'
import '../../../../components/wizard/wizard.css'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { appPaths, navigate, type TrackStep } from '../../../../routes/appRoute.ts'
import { listAddress } from '../../../../routes/listReturn.ts'
import { followLink } from '../../list/followLink.ts'
import { ft } from './flowText.ts'
import '../../detail/RequestDetailPage.css'
import '../hub/TeamRequestsHubPage.css'
import './TrackFlow.css'

export type FlowStep = 'search' | TrackStep

const STEPS: readonly FlowStep[] = ['search', 'tracking', 'details', 'actions']

type TrackFlowLayoutProps = {
  step: FlowStep
  /** The request steps 2 to 4 are for; null until one is found, and they can't be opened. */
  requestId: number | null
  subtitle: string
  /** The request's number and status. */
  meta?: ReactNode
  actions?: ReactNode
  children: ReactNode
}

/** The tracking flow's frame: Back to Team Requests, the title and the four steps, which are addresses to move between freely. */
export function TrackFlowLayout({ step, requestId, subtitle, meta, actions, children }: TrackFlowLayoutProps) {
  return (
    <div className="track">
      <PageHeader
        title={ft('title')}
        icon={<Route size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'team', label: ft('back'), href: listAddress('team') },
          { id: step, label: ft(`steps.${step}`) },
        ]}
        breadcrumbLabel={ft('breadcrumbLabel')}
        onNavigate={(href) => navigate(href)}
        meta={meta}
        actions={actions}
      />
      <p className="hub__subtitle">{subtitle}</p>
      <nav className="stepper track__steps print-hidden" aria-label={ft('stepsLabel')}>
        <ol className="stepper__list">
          {STEPS.map((id, index) => {
            // Step 1 as it was left, with its search.
            const href = id === 'search' ? listAddress('track') : requestId === null ? null : appPaths.trackRequest(requestId, id)
            const current = id === step
            const content = (
              <>
                <span className="stepper__marker" aria-hidden="true">
                  {index + 1}
                </span>
                <span className="stepper__text">
                  <span className="stepper__label">{ft(`steps.${id}`)}</span>
                  {href === null ? <span className="visually-hidden">, {ft('stepUnavailable')}</span> : null}
                </span>
              </>
            )
            return (
              <li key={id} className={`stepper__step stepper__step--${current ? 'current' : 'upcoming'}`}>
                {href === null || current ? (
                  <span className="stepper__button stepper__button--static" aria-current={current ? 'page' : undefined}>
                    {content}
                  </span>
                ) : (
                  <a className="stepper__button" href={href} onClick={(event) => followLink(event, href)}>
                    {content}
                  </a>
                )}
              </li>
            )
          })}
        </ol>
      </nav>
      {children}
    </div>
  )
}
