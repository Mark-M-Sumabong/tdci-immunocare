import type { RecordUpdateInput } from '../types.ts'
import { ht } from './recordsText.ts'

export type UpdateForm = { reasonCode: string; dueDate: string; assigneeUserId: string }
export type UpdateErrors = Partial<Record<keyof UpdateForm, string>>

export const EMPTY_UPDATE: UpdateForm = { reasonCode: '', dueDate: '', assigneeUserId: '' }

/** The input when the form is complete, else what is missing. The server checks it all again. */
export function readUpdateForm(form: UpdateForm, today: string): { input: RecordUpdateInput } | { errors: UpdateErrors } {
  const errors: UpdateErrors = {}
  if (!form.reasonCode) errors.reasonCode = ht('update.reasonMissing')
  if (form.dueDate && form.dueDate < today) errors.dueDate = ht('update.dueDatePassed')
  if (!form.assigneeUserId) errors.assigneeUserId = ht('update.assigneeMissing')
  return Object.keys(errors).length > 0
    ? { errors }
    : { input: { reasonCode: form.reasonCode, dueDate: form.dueDate || null, assigneeUserId: Number(form.assigneeUserId) } }
}
