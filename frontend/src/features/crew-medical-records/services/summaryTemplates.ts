import type { SummaryTemplates, SummaryTemplateValues } from '../actions/medicalSummary/types.ts'
import { recordsDone, recordsJson } from './recordsHttp.ts'

/** The signed-in user's own templates (E8): no crew data in them. */
export interface SummaryTemplatesService {
  list(signal?: AbortSignal): Promise<SummaryTemplates>
  /** Answers the whole list. */
  save(values: SummaryTemplateValues): Promise<SummaryTemplates>
  remove(id: number): Promise<void>
}

const PATH = '/me/summary-templates'

export const apiSummaryTemplatesService: SummaryTemplatesService = {
  list: (signal) => recordsJson<SummaryTemplates>(PATH, { signal }),
  save: (values) => recordsJson<SummaryTemplates>(PATH, { method: 'POST', body: values }),
  remove: (id) => recordsDone(`${PATH}/${id}`, { method: 'DELETE' }),
}
