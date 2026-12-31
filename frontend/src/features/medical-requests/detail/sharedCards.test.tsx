import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import type { NextAction, NextActionKey } from '../types/requestDetail.ts'
import { NextActionCard } from './sharedCards.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const action = (key: NextActionKey): NextAction => ({
  key,
  params: { approverRoles: null, appointmentDate: null, clinicName: null, receivingTeam: 'Planning & Deployment' },
  yourTurn: false,
})
const card = (key: NextActionKey, onCreateClearance?: () => void) =>
  renderToStaticMarkup(<NextActionCard nextAction={action(key)} actions={[]} onAction={() => undefined} onCreateClearance={onCreateClearance} />)

describe('the next action of a finalized request', () => {
  const start = () => undefined

  it.each(['onboarding-deployment', 'onboarding-with-restrictions'] as const)('%s offers a deployment clearance to those who may prepare one', (key) => {
    expect(card(key, start)).toContain('Create Deployment Clearance')
    expect(card(key)).not.toContain('Create Deployment Clearance')
  })

  it.each(['clearance-expired', 'replacement-required', 'request-completed'] as const)('%s does not', (key) => {
    expect(card(key, start)).not.toContain('Create Deployment Clearance')
  })
})
