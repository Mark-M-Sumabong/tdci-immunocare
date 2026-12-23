import type { RichTextComposerTexts } from '../../../../../components/communication/RichTextComposer.tsx'
import { hasText } from '../../../../../i18n/i18n.ts'
import { ApiProblem, describeProblem } from '../../../services/http.ts'
import { dt } from '../../detailText.ts'
import type { Person } from './types.ts'

/** A text under `medicalRequests.detail.communication.*`. */
export function ct(key: string, options?: Record<string, unknown>): string {
  return dt(`communication.${key}`, options)
}

const has = (key: string) => hasText(`medicalRequests.detail.communication.${key}`)

/** A value's word from a group of texts ("audiences.Clinic" → "Clinic"); one this screen doesn't know is shown as sent. */
export function word(group: string, value: string): string {
  return has(`${group}.${value}`) ? ct(`${group}.${value}`) : value
}

/** A person's name: "System" for automated posts, "Unknown user" when the server had no name. */
export function personName(person: Pick<Person, 'kind' | 'name'> | null | undefined): string {
  if (!person || person.kind === 'System') {
    return ct('people.system')
  }
  return person.name || ct('people.unknown')
}

/** What a person is: roles for a user, a title for a contact or crew member, or their kind. */
export function personDetail(person: Pick<Person, 'kind' | 'detail'>): string | null {
  if (person.detail) {
    return person.detail
  }
  return person.kind === 'ClinicContact' || person.kind === 'CrewMember' ? word('people.contactKinds', person.kind) : null
}

/**
 * A sentence about a failed call: the tab's own text for the problem codes of section 19, the forbidden text for a
 * 403 (the shared message names another feature), a 400's field messages, and otherwise the API's message.
 */
export function problemText(error: unknown): string {
  if (error instanceof ApiProblem) {
    if (error.code && has(`problems.${error.code}`)) {
      return ct(`problems.${error.code}`)
    }
    if (error.kind === 'forbidden') {
      return ct('forbidden')
    }
    // A 400's own sentences ("This file is already attached.") say more than its title.
    const fieldMessages = Object.values(error.fieldErrors).flatMap((messages) => messages ?? [])
    if (fieldMessages.length > 0) {
      return fieldMessages.join(' ')
    }
  }
  return describeProblem(error)
}

/** The problem's code (e.g. 'stale'), or null. */
export function problemCode(error: unknown): string | null {
  return error instanceof ApiProblem ? error.code : null
}

const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform)

/** The composer's texts, in this language. */
export function composerTexts(): RichTextComposerTexts {
  return {
    toolbar: ct('composer.toolbar'),
    bold: ct('composer.bold'),
    italic: ct('composer.italic'),
    list: ct('composer.list'),
    link: ct('composer.link'),
    linkPlaceholder: ct('composer.linkPlaceholder'),
    mention: ct('composer.mention'),
    attach: ct('composer.attach'),
    mentionList: ct('composer.mentionList'),
    mentionSearching: ct('composer.mentionSearching'),
    mentionNone: ct('composer.mentionNone'),
    mentionFailed: ct('composer.mentionFailed'),
    sendHint: ct(isMac ? 'composer.sendHintMac' : 'composer.sendHint'),
    counter: (length, max) => ct('composer.counter', { length: length.toLocaleString('en'), max: max.toLocaleString('en') }),
  }
}
