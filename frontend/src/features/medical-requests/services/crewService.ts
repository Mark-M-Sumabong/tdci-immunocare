import type { CrewPage } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/** Finds active crew members of the client (Crew / Employee search). */
export interface CrewService {
  /** Matches on family name, given name or employee number; `page` starts at 1. Empty text lists everyone. */
  search(text: string, page: number, signal?: AbortSignal): Promise<CrewPage>
}

export const apiCrewService: CrewService = {
  search: (text, page, signal) => requestJson<CrewPage>('/lookups/crew', { query: { search: text, page }, signal }),
}
