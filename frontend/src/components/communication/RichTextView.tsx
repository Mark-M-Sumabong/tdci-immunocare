import type { ReactNode } from 'react'
import { safeHref, type RichDocument, type RichSpan } from './richText.ts'
import './communication.css'

type RichTextViewProps = {
  /** The body as the server parsed it (B2). */
  document: RichDocument
  /** Read with a link that opens in a new tab, e.g. "(opens in a new tab)". */
  newTabLabel: string
  className?: string
}

/**
 * A message body, built as React elements from the server's tree: paragraphs, bulleted lists, bold, italic, links and
 * mentions. No HTML is ever parsed or injected (`dangerouslySetInnerHTML` is not used), so `<script>` in a message is
 * shown as text. A link is rendered only for http, https and mailto addresses, and opens in a new tab without access to
 * this page (`rel="noopener noreferrer"`); any other link is shown as its text.
 */
export function RichTextView({ document, newTabLabel, className }: RichTextViewProps) {
  return (
    <div className={`rich-text${className ? ` ${className}` : ''}`}>
      {document.blocks.map((block, index) =>
        block.type === 'list' ? (
          <ul key={index}>
            {(block.items ?? []).map((item, itemIndex) => (
              <li key={itemIndex}>{renderSpans(item, newTabLabel)}</li>
            ))}
          </ul>
        ) : (
          <p key={index}>{renderSpans(block.spans ?? [], newTabLabel)}</p>
        ),
      )}
    </div>
  )
}

function renderSpans(spans: readonly RichSpan[], newTabLabel: string): ReactNode[] {
  return spans.map((span, index) => renderSpan(span, index, newTabLabel))
}

function renderSpan(span: RichSpan, key: number, newTabLabel: string): ReactNode {
  switch (span.type) {
    case 'bold':
      return <strong key={key}>{renderSpans(span.children ?? [], newTabLabel)}</strong>
    case 'italic':
      return <em key={key}>{renderSpans(span.children ?? [], newTabLabel)}</em>
    case 'link': {
      const href = safeHref(span.href)
      const text = span.text || span.href || ''
      return href ? (
        <a key={key} href={href} target="_blank" rel="noopener noreferrer">
          {text}
          <span className="visually-hidden"> {newTabLabel}</span>
        </a>
      ) : (
        <span key={key}>{text}</span>
      )
    }
    case 'mention':
      return (
        <span key={key} className="rich-text__mention">
          @{span.text ?? ''}
        </span>
      )
    default:
      // `text`, and any span type this screen doesn't know yet: its text, never markup.
      return span.children ? <span key={key}>{renderSpans(span.children, newTabLabel)}</span> : (span.text ?? '')
  }
}
