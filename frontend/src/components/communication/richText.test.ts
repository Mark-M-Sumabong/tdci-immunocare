import { describe, expect, it } from 'vitest'
import {
  documentSource,
  insertLink,
  insertMention,
  looksClinical,
  mentionedUserIds,
  mentionQueryAt,
  mentionToken,
  plainText,
  safeHref,
  toggleList,
  wrapSelection,
} from './richText.ts'

describe('safeHref', () => {
  it('keeps http, https and mailto addresses', () => {
    expect(safeHref('https://example.com/a?b=1')).toBe('https://example.com/a?b=1')
    expect(safeHref('http://example.com')).toBe('http://example.com/')
    expect(safeHref('mailto:clinic@example.com')).toBe('mailto:clinic@example.com')
  })

  it('drops every other scheme and anything that isn’t an address', () => {
    expect(safeHref('javascript:alert(1)')).toBeNull()
    expect(safeHref('JaVaScRiPt:alert(1)')).toBeNull()
    expect(safeHref('data:text/html,<script>alert(1)</script>')).toBeNull()
    expect(safeHref('vbscript:x')).toBeNull()
    expect(safeHref('/relative')).toBeNull()
    expect(safeHref('')).toBeNull()
    expect(safeHref(null)).toBeNull()
  })
})

describe('the toolbar edits', () => {
  it('wraps the selection, or places the caret inside an empty pair', () => {
    expect(wrapSelection('make this bold', 5, 9, '**')).toEqual({ text: 'make **this** bold', selectionStart: 7, selectionEnd: 11 })
    expect(wrapSelection('ab', 1, 1, '*')).toEqual({ text: 'a**b', selectionStart: 2, selectionEnd: 2 })
  })

  it('turns the touched lines into a list, and back', () => {
    const listed = toggleList('one\ntwo\nthree', 0, 6)
    expect(listed.text).toBe('- one\n- two\nthree')
    expect(toggleList(listed.text, 0, 10).text).toBe('one\ntwo\nthree')
  })

  it('inserts a link with the address selected', () => {
    const edit = insertLink('see docs', 4, 8, 'link')
    expect(edit.text).toBe('see [docs](https://)')
    expect(edit.text.slice(edit.selectionStart, edit.selectionEnd)).toBe('https://')
    expect(insertLink('', 0, 0, 'link').text).toBe('[link](https://)')
  })
})

describe('mentions', () => {
  it('finds the query being typed after an @', () => {
    expect(mentionQueryAt('Hi @an', 6)).toEqual({ query: 'an', start: 3 })
    expect(mentionQueryAt('@', 1)).toEqual({ query: '', start: 0 })
    expect(mentionQueryAt('mail me@example', 15)).toBeNull()
    expect(mentionQueryAt('Hi @ana reyes', 13)).toBeNull()
  })

  it('writes a token the server reads, without brackets from the name', () => {
    expect(mentionToken({ userId: 42, name: 'Ana Reyes' })).toBe('@[Ana Reyes](user:42)')
    expect(mentionToken({ userId: 7, name: 'Dr. [Test] (MD)' })).toBe('@[Dr. Test MD](user:7)')
    expect(mentionToken({ userId: 9, name: '[]' })).toBe('@[User 9](user:9)')
  })

  it('replaces the typed query with the token and a space', () => {
    expect(insertMention('Hi @an, thanks', 3, 6, { userId: 42, name: 'Ana' })).toEqual({
      text: 'Hi @[Ana](user:42) , thanks',
      selectionStart: 19,
      selectionEnd: 19,
    })
  })

  it('lists the mentioned users once each', () => {
    expect(mentionedUserIds('@[A](user:1) and @[B](user:2), again @[A](user:1)')).toEqual([1, 2])
  })
})

describe('looksClinical', () => {
  const keywords = ['result', 'results', 'positive', 'drug test', 'pregnan', 'lab', 'medication']

  it('finds a keyword as a word or its plural, any case', () => {
    expect(looksClinical('The RESULT is in', keywords)).toBe(true)
    expect(looksClinical('Two labs pending', keywords)).toBe(true)
    expect(looksClinical('Drug   test scheduled', keywords)).toBe(true)
  })

  it('finds a long keyword at the start of a word', () => {
    expect(looksClinical('She is pregnant', keywords)).toBe(true)
    expect(looksClinical('New medications', keywords)).toBe(true)
  })

  it('ignores a short keyword inside another word', () => {
    expect(looksClinical('Please label the box', keywords)).toBe(false)
    expect(looksClinical('Transport is booked', keywords)).toBe(false)
  })
})

describe('plainText', () => {
  it('flattens paragraphs, lists, formatting and mentions', () => {
    expect(
      plainText({
        blocks: [
          { type: 'paragraph', spans: [{ type: 'text', text: 'Hi ' }, { type: 'mention', text: 'Ana', userId: 4 }, { type: 'bold', children: [{ type: 'text', text: '!' }] }] },
          { type: 'list', items: [[{ type: 'text', text: 'one' }], [{ type: 'link', text: 'two', href: 'https://x.example' }]] },
        ],
      }),
    ).toBe('Hi @Ana!\n- one\n- two')
  })
})

describe('documentSource', () => {
  it('writes the formatting back in the small format', () => {
    const document = {
      blocks: [
        {
          type: 'paragraph',
          spans: [
            { type: 'text', text: 'See ' },
            { type: 'bold', children: [{ type: 'text', text: 'today' }] },
            { type: 'text', text: ', ' },
            { type: 'italic', children: [{ type: 'text', text: 'please' }] },
            { type: 'text', text: ' ' },
            { type: 'link', text: 'portal', href: 'https://example.test/a' },
            { type: 'text', text: ' ' },
            { type: 'mention', text: 'Ana Reyes', userId: 7 },
          ],
        },
        { type: 'list', items: [[{ type: 'text', text: 'one' }], [{ type: 'text', text: 'two' }]] },
      ],
    }
    expect(documentSource(document)).toBe('See **today**, *please* [portal](https://example.test/a) @[Ana Reyes](user:7)\n- one\n- two')
  })
})
