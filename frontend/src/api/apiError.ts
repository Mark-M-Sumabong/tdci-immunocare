import { SessionEndedError } from './apiFetch.ts'

/** Turns a failed API call into a sentence for the screen. */
export function describeApiError(error: unknown, timeoutMs: number): string {
  if (error instanceof DOMException && error.name === 'TimeoutError') {
    return `The API did not respond within ${Math.round(timeoutMs / 1000)} seconds.`
  }
  if (error instanceof SessionEndedError) {
    return error.message
  }
  if (error instanceof Error && error.message.startsWith('The API')) {
    return error.message
  }
  return 'The API is unavailable. Make sure it is running.'
}
