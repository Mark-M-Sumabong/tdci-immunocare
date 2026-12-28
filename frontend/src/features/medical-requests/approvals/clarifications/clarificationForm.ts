import { MAX_RECIPIENTS, type ClarificationInput, type ClarificationOptions, type ClarificationRecipient, type ClarificationRecipientGroup } from '../types.ts'

// The Send Clarification dialog's rules that need no screen. The server checks everything again.

export type ClarificationForm = {
  reasonCode: string
  message: string
  recipientUserIds: readonly number[]
  crewUpdate: boolean
}

/** The user's draft, else an empty form for the people the server preselects. Someone who may no longer be asked is left out. */
export function initialForm(options: ClarificationOptions): ClarificationForm {
  const { draft, reasons, recipients } = options
  const offered = new Set(recipients.map((person) => person.userId))
  return {
    reasonCode: reasons.some((reason) => reason.code === draft?.reasonCode) ? (draft?.reasonCode ?? '') : '',
    message: draft?.message ?? '',
    recipientUserIds: draft ? draft.recipientUserIds.filter((id) => offered.has(id)) : recipients.filter((person) => person.preselected).map((person) => person.userId),
    crewUpdate: options.crewUpdateAllowed && (draft?.crewUpdate ?? false),
  }
}

export type FormProblem = { key: string; count?: number }

/** What is missing before it can be sent; keys under `send`. */
export function formProblems(form: ClarificationForm, recipients: readonly ClarificationRecipient[]): Partial<Record<'reasonCode' | 'message' | 'recipientUserIds', FormProblem>> {
  const chosen = recipients.filter((person) => form.recipientUserIds.includes(person.userId))
  const people: FormProblem | null =
    chosen.length === 0 ? { key: 'recipientsMissing' }
    : chosen.length > MAX_RECIPIENTS ? { key: 'tooMany', count: MAX_RECIPIENTS }
    : !chosen.some((person) => person.canRespond) ? { key: 'nobodyAnswers' }
    : null
  return {
    ...(form.reasonCode ? {} : { reasonCode: { key: 'reasonMissing' } }),
    ...(form.message.trim() ? {} : { message: { key: 'messageMissing' } }),
    ...(people ? { recipientUserIds: people } : {}),
  }
}

export function toInput(form: ClarificationForm, attachmentIds: number[]): ClarificationInput {
  return {
    reasonCode: form.reasonCode || null,
    message: form.message.trim() || null,
    recipientUserIds: [...form.recipientUserIds],
    attachmentIds,
    crewUpdate: form.crewUpdate,
  }
}

export function toggle(ids: readonly number[], id: number, on: boolean): readonly number[] {
  return on ? (ids.includes(id) ? ids : [...ids, id]) : ids.filter((known) => known !== id)
}

export const inGroup = (people: readonly ClarificationRecipient[], group: ClarificationRecipientGroup) => people.filter((person) => person.group === group)
