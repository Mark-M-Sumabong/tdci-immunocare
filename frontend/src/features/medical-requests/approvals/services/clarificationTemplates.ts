import { requestJson } from '../../services/http.ts'

/** "Insert suggested text": fixed wording per reason, filled in by the server with the request's own details, nothing clinical. */
export interface ClarificationTemplatesService {
  get(requestId: number, reasonCode: string, signal?: AbortSignal): Promise<string>
}

export const apiClarificationTemplatesService: ClarificationTemplatesService = {
  get: async (id, reason, signal) => (await requestJson<{ text: string }>(`/${id}/clarifications/template`, { query: { reason }, signal })).text,
}
