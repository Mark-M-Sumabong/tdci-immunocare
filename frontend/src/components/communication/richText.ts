// The small message format of the Notes & Communication tab (medical-request-audit-communication.md, B2), on the
// browser's side: the tree the server sends, and the pure helpers the composer uses to write the source text. The
// server parses the source; nothing here turns text into HTML.

/** One inline piece of a message: text, bold or italic (with children), a link, or a mention. */
export type RichSpan = {
  type: string
  text?: string | null
  children?: readonly RichSpan[] | null
  href?: string | null
  userId?: number | null
}

/** A paragraph (`spans`) or a bulleted list (`items`, each a list of spans). */
export type RichBlock = {
  type: string
  spans?: readonly RichSpan[] | null
  items?: readonly (readonly RichSpan[])[] | null
}

/** A message body as the server parsed it. */
export type RichDocument = {
  blocks: readonly RichBlock[]
}

/** Someone the `@` picker offers. */
export type MentionCandidate = {
  userId: number
  name: string
  detail: string | null
}

/** The link schemes kept (B2). The server already drops others; this is a second check before an `href` is rendered. */
const SAFE_SCHEMES = ['https:', 'http:', 'mailto:']

/** The `href` when it is an http, https or mailto address; null otherwise (the link is then shown as text). */
export function safeHref(href: string | null | undefined): string | null {
  if (!href) {
    return null
  }
  try {
    const url = new URL(href)
    return SAFE_SCHEMES.includes(url.protocol) ? url.href : null
  } catch {
    return null
  }
}

/** The text of a body, without formatting: for a preview, a search or an optimistic message. */
export function plainText(document: RichDocument): string {
  const spanText = (spans: readonly RichSpan[] | null | undefined): string =>
    (spans ?? []).map((span) => (span.children ? spanText(span.children) : span.type === 'mention' ? `@${span.text ?? ''}` : (span.text ?? ''))).join('')
  return document.blocks
    .map((block) => (block.type === 'list' ? (block.items ?? []).map((item) => `- ${spanText(item)}`).join('\n') : spanText(block.spans)))
    .join('\n')
}

/**
 * The small format (B2) a parsed body came from: bold, italic, lists, links and mentions written back, so editing a
 * message or saving a note again keeps its formatting. Parsing the result gives the same tree.
 */
export function documentSource(document: RichDocument): string {
  const spans = (list: readonly RichSpan[] | null | undefined): string =>
    (list ?? [])
      .map((span) => {
        switch (span.type) {
          case 'bold':
            return `**${spans(span.children)}**`
          case 'italic':
            return `*${spans(span.children)}*`
          case 'link':
            return span.href ? `[${span.text ?? ''}](${span.href})` : (span.text ?? '')
          case 'mention':
            return span.userId != null ? mentionToken({ name: span.text ?? '', userId: span.userId }) : `@${span.text ?? ''}`
          default:
            return span.children ? spans(span.children) : (span.text ?? '')
        }
      })
      .join('')
  return document.blocks
    .map((block) => (block.type === 'list' ? (block.items ?? []).map((item) => `- ${spans(item)}`).join('\n') : spans(block.spans)))
    .join('\n')
}

/** A body of plain text, one paragraph a line: what an optimistic message shows until the server's version arrives. */
export function plainDocument(source: string): RichDocument {
  return { blocks: source.split('\n').map((line) => ({ type: 'paragraph', spans: [{ type: 'text', text: line }] })) }
}

/** An edit of the source text: the new text and where the selection goes. */
export type TextEdit = {
  text: string
  selectionStart: number
  selectionEnd: number
}

/** Wraps the selection in a marker (`**` bold, `*` italic); with nothing selected, places the caret between a pair. */
export function wrapSelection(text: string, start: number, end: number, marker: string): TextEdit {
  const selected = text.slice(start, end)
  const next = `${text.slice(0, start)}${marker}${selected}${marker}${text.slice(end)}`
  return { text: next, selectionStart: start + marker.length, selectionEnd: end + marker.length }
}

/** Starts every line the selection touches with `- ` (a bulleted list); lines that already start so are left alone. */
export function toggleList(text: string, start: number, end: number): TextEdit {
  const lineStart = text.lastIndexOf('\n', start - 1) + 1
  const nextBreak = text.indexOf('\n', end)
  const lineEnd = nextBreak === -1 ? text.length : nextBreak
  const lines = text.slice(lineStart, lineEnd).split('\n')
  const allListed = lines.every((line) => line.startsWith('- '))
  const changed = lines.map((line) => (allListed ? line.slice(2) : line.startsWith('- ') ? line : `- ${line}`)).join('\n')
  const next = `${text.slice(0, lineStart)}${changed}${text.slice(lineEnd)}`
  return { text: next, selectionStart: lineStart, selectionEnd: lineStart + changed.length }
}

/** Turns the selection into `[text](https://)` with the address selected, ready to type over. */
export function insertLink(text: string, start: number, end: number, placeholderText: string): TextEdit {
  const label = text.slice(start, end) || placeholderText
  const address = 'https://'
  const inserted = `[${label}](${address})`
  const next = `${text.slice(0, start)}${inserted}${text.slice(end)}`
  const addressStart = start + label.length + 3
  return { text: next, selectionStart: addressStart, selectionEnd: addressStart + address.length }
}

/** The `@` query being typed just before the caret ("@ana" → "ana"), or null when the caret isn't in one. */
export function mentionQueryAt(text: string, caret: number): { query: string; start: number } | null {
  const before = text.slice(0, caret)
  const match = /(^|[\s(])@([^\s@[\]()]{0,40})$/.exec(before)
  if (!match) {
    return null
  }
  return { query: match[2], start: caret - match[2].length - 1 }
}

/** The source token of a mention: `@[Name](user:42)`. Brackets in a name would end the token early, so they are dropped. */
export function mentionToken(candidate: Pick<MentionCandidate, 'userId' | 'name'>): string {
  const name = candidate.name.replace(/[[\]()]/g, '').trim() || `User ${candidate.userId}`
  return `@[${name}](user:${candidate.userId})`
}

/** Replaces the `@query` that starts at `start` and ends at the caret with the mention's token and a space. */
export function insertMention(text: string, start: number, caret: number, candidate: Pick<MentionCandidate, 'userId' | 'name'>): TextEdit {
  const token = `${mentionToken(candidate)} `
  const next = `${text.slice(0, start)}${token}${text.slice(caret)}`
  const position = start + token.length
  return { text: next, selectionStart: position, selectionEnd: position }
}

/** The user ids mentioned in a source text, in order, once each. */
export function mentionedUserIds(source: string): number[] {
  const ids = [...source.matchAll(/@\[[^\]]*\]\(user:(\d+)\)/g)].map((match) => Number(match[1]))
  return [...new Set(ids)]
}

/** Keywords this long also match as the start of a longer word ("pregnan" in "pregnancy", "medication" in "medications"). */
const PREFIX_KEYWORD_LENGTH = 6

/**
 * Whether the text names one of the server's clinical keywords (B3), for the composer's notice: as a whole word or its
 * plural, and a long keyword also as the start of a word. Case doesn't matter. The notice never blocks sending, and the
 * server's own check decides the message's `looksClinical`.
 */
export function looksClinical(source: string, keywords: readonly string[]): boolean {
  const text = source.toLowerCase()
  return keywords.some((keyword) => {
    const word = keyword.trim().toLowerCase()
    if (!word) {
      return false
    }
    const escaped = word.replace(/[.*+?^${}()|[\]\\]/g, '\\$&').replace(/ /g, '\\s+')
    const ending = word.length >= PREFIX_KEYWORD_LENGTH ? '' : 's?($|[^\\p{L}\\p{N}])'
    return new RegExp(`(^|[^\\p{L}\\p{N}])${escaped}${ending}`, 'u').test(text)
  })
}
