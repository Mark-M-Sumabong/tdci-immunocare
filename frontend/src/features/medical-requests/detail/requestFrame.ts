import type { RequestDetail } from '../types/requestDetail.ts'

/** Completed through Finalize & Release (F10): older Completed requests keep today's frame. */
export function isFinalized(detail: RequestDetail): boolean {
  return detail.finalized === true
}
