/** The communication endpoints are under `/api` (threads, messages and note items have their own paths, section 19.1). */
export const API_BASE = '/api'

/** The problem codes of section 19 the screen reacts to. */
export const CommunicationProblem = {
  /** 409: B8 refuses this on a closed request. */
  RequestClosed: 'request-closed',
  /** 409: someone changed it since it was loaded. */
  Stale: 'stale',
  /** 409: the 15-minute edit window (B4) has passed. */
  EditWindow: 'edit-window-passed',
  /** 409: the thread is closed; reopen it to post. */
  ThreadClosed: 'thread-closed',
  /** 409: the message was retracted. */
  Retracted: 'retracted',
  /** 409: only the author (or recorder) may change it. */
  NotYours: 'not-yours',
  /** 409: an outgoing update with nobody to receive it (e.g. no approver may read it). */
  NoRecipients: 'no-recipients',
} as const

/** A new key per attempt of a create; reused when the same attempt is retried after no answer. */
export function newIdempotencyKey(): string {
  return crypto.randomUUID()
}
