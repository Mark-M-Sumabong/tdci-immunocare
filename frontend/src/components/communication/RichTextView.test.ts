import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import type { RichDocument } from './richText.ts'
import { RichTextView } from './RichTextView.tsx'

const render = (document: RichDocument) => renderToStaticMarkup(createElement(RichTextView, { document, newTabLabel: '(opens in a new tab)' }))

describe('RichTextView', () => {
  it('shows markup in a message as text, never as HTML', () => {
    const html = render({
      blocks: [{ type: 'paragraph', spans: [{ type: 'text', text: '<script>alert(1)</script><img src=x onerror=alert(1)>' }] }],
    })
    expect(html).not.toContain('<script')
    expect(html).not.toContain('<img')
    expect(html).toContain('&lt;script&gt;alert(1)&lt;/script&gt;')
  })

  it('renders a safe link in a new tab without access to this page', () => {
    const html = render({ blocks: [{ type: 'paragraph', spans: [{ type: 'link', text: 'Portal', href: 'https://portal.example/x' }] }] })
    expect(html).toContain('href="https://portal.example/x"')
    expect(html).toContain('target="_blank"')
    expect(html).toContain('rel="noopener noreferrer"')
    expect(html).toContain('(opens in a new tab)')
  })

  it('shows a link with any other scheme as its text only', () => {
    const html = render({ blocks: [{ type: 'paragraph', spans: [{ type: 'link', text: 'click', href: 'javascript:alert(1)' }] }] })
    expect(html).not.toContain('href')
    expect(html).not.toContain('javascript')
    expect(html).toContain('click')
  })

  it('builds paragraphs, lists, bold, italic and mentions', () => {
    const html = render({
      blocks: [
        {
          type: 'paragraph',
          spans: [
            { type: 'bold', children: [{ type: 'text', text: 'Done' }, { type: 'italic', children: [{ type: 'text', text: ' now' }] }] },
            { type: 'mention', text: 'Ana Reyes', userId: 4 },
          ],
        },
        { type: 'list', items: [[{ type: 'text', text: 'one' }], [{ type: 'text', text: 'two' }]] },
      ],
    })
    expect(html).toBe(
      '<div class="rich-text"><p><strong>Done<em> now</em></strong><span class="rich-text__mention">@Ana Reyes</span></p><ul><li>one</li><li>two</li></ul></div>',
    )
  })

  it('shows the text of a span type it doesn’t know', () => {
    expect(render({ blocks: [{ type: 'paragraph', spans: [{ type: 'strike', text: '<b>x</b>' }] }] })).toBe(
      '<div class="rich-text"><p>&lt;b&gt;x&lt;/b&gt;</p></div>',
    )
  })
})
