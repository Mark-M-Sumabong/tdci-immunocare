import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../auth/permissions.ts'
import { canOpen, visibleNavigation } from '../../layouts/navigation.ts'
import { RequestPipeline } from './RequestPipeline.tsx'
import { UpcomingAppointments } from './UpcomingAppointments.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const pipeline = { requested: 1, scheduled: 2, inProgress: 3, forReview: 4, completed: 5 }

describe('nothing on screen leads nowhere', () => {
  it('the pipeline links to the requests only for those who may open them', () => {
    expect(renderToStaticMarkup(<RequestPipeline pipeline={pipeline} onViewDetails={() => undefined} />)).toContain('View Details')
    expect(renderToStaticMarkup(<RequestPipeline pipeline={pipeline} />)).not.toContain('<button')
  })

  it('the appointments have no link: there is no schedule page', () => {
    const day = { date: '2026-12-31', appointments: [{ id: 'a', time: '08:00', crewCount: 1, type: 'PEME', clinic: 'Clinic' }] }
    expect(renderToStaticMarkup(<UpcomingAppointments day={day} />)).not.toContain('<button')
  })

  it('the menu leaves out the pages that are not built, whatever the permissions', () => {
    const everything = Object.values(Permission)
    const keys = visibleNavigation(everything).map((item) => item.key)
    expect(keys).not.toContain('reports')
    expect(canOpen(everything, 'reports')).toBe(false)
  })

  it('the menu has the clinics for those who may see them', () => {
    expect(canOpen([Permission.ClinicsView], 'clinics')).toBe(true)
    expect(canOpen(Object.values(Permission).filter((code) => code !== Permission.ClinicsView), 'clinics')).toBe(false)
  })
})
