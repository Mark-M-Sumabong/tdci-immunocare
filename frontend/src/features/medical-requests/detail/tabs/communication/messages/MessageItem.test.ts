import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import type { Message } from '../types.ts'
import { MessageItem } from './MessageItem.tsx'

// The item's imports reach the API client, which reads the page's address when it loads; the texts read the saved language.
vi.hoisted(() => {
  vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} })
  vi.stubGlobal('localStorage', { getItem: () => null, setItem: () => undefined })
  vi.stubGlobal('document', { documentElement: {} })
})

const own = {
  id: 1,
  author: { kind: 'User', name: 'Ana Reyes', detail: null, userId: 7, contactId: null },
  recordedBy: null,
  source: 'App',
  postedAt: '2026-12-28T08:00:00Z',
  editedAt: null,
  retracted: false,
  body: null,
  attachments: [],
  looksClinical: false,
  mine: true,
  version: 1,
} as unknown as Message

const nothing = () => undefined
const render = (may: Pick<Message, 'editable' | 'retractable'>) =>
  renderToStaticMarkup(
    createElement(MessageItem, {
      message: { ...own, ...may },
      focused: false,
      canMarkAsNote: false,
      onMarkAsNote: nothing,
      onEdit: () => Promise.resolve(null),
      onRetract: () => Promise.resolve(null),
      onOpenFile: nothing,
      onDownloadFile: nothing,
    }),
  )

describe('MessageItem', () => {
  it('has a menu only where the server lets the viewer edit or retract', () => {
    expect(render({ editable: true, retractable: true })).toContain('aria-haspopup')
    expect(render({ editable: false, retractable: true })).toContain('aria-haspopup')
    expect(render({ editable: false, retractable: false })).not.toContain('aria-haspopup')
  })
})
