import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { SUMMARY_FORMATS, type SummaryFormat, type SummaryPreview, type SummarySection, type SummaryTemplate, type SummaryType, type SummaryValues } from './types.ts'
import { st } from './summaryText.ts'

export type SummaryForm = { type: SummaryType; from: string; to: string; sections: SummarySection[]; format: SummaryFormat; notes: string }

/** What the setup starts with: the server's period and the first type the viewer may make. */
export function startForm(start: SummaryPreview): SummaryForm {
  const type = start.types.find((option) => option.available) ?? start.types[0]
  return { type: type.code, from: start.content.from, to: start.content.to, sections: type.sections, format: 'pdf', notes: '' }
}

/** Another type starts with its own sections. */
export function withType(form: SummaryForm, code: SummaryType, options: SummaryPreview): SummaryForm {
  return { ...form, type: code, sections: options.types.find((option) => option.code === code)?.sections ?? form.sections }
}

/** A template says what to make, never for which period or with what notes. */
export function withTemplate(form: SummaryForm, template: SummaryTemplate, canShare: boolean): SummaryForm {
  return { ...form, type: template.type, sections: template.sections, format: template.format === 'share' && !canShare ? 'pdf' : template.format }
}

export function checkForm(form: SummaryForm, today: string): FieldErrors {
  return {
    ...(!form.from ? { from: [st('errors.from')] } : form.to && form.from > form.to ? { from: [st('errors.order')] } : {}),
    ...(!form.to ? { to: [st('errors.to')] } : form.to > today ? { to: [st('errors.future')] } : {}),
    ...(form.sections.length === 0 ? { sections: [st('errors.sections')] } : {}),
  }
}

export function summaryValues(form: SummaryForm): SummaryValues {
  const { type, from, to, sections } = form
  return { type, from, to, sections, notes: form.notes.trim() || null }
}

/** `?made=pdf`: the page was opened by generating the summary, and what to do with it first. */
export function readMade(search: string): SummaryFormat | null {
  const made = new URLSearchParams(search).get('made')
  return SUMMARY_FORMATS.find((format) => format === made) ?? null
}
