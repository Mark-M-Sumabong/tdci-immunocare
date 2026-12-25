import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { CommunicationOptions } from './CommunicationOptions.tsx'

// The panel's imports reach the API client, which reads the page's address when it loads; the texts read the saved language.
vi.hoisted(() => {
  vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} })
  vi.stubGlobal('localStorage', { getItem: () => null, setItem: () => undefined })
  vi.stubGlobal('document', { documentElement: {} })
})

const render = (canSendExternal: boolean) =>
  renderToStaticMarkup(createElement(CommunicationOptions, { canSendExternal, closed: false, crewName: null, onSend: () => Promise.resolve(null) }))

describe('CommunicationOptions', () => {
  it('offers all three outgoing updates to who may send them, and nothing to anyone else', () => {
    expect(render(true).match(/<button/g)).toHaveLength(3)
    expect(render(false)).toBe('')
  })
})
