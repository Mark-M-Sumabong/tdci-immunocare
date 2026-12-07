import { t } from '../../../i18n/i18n.ts'
import type { ReadinessRule, ReadinessRuleKey, ReadinessStep } from '../types/medicalRequest.ts'

/** The wizard step that fixes a rule (the ids of wizardConfig.ts). */
export const READINESS_STEP_IDS: Record<ReadinessStep, string> = {
  requestDetails: 'request-details',
  serviceCoverage: 'service-coverage',
  clinicSchedule: 'clinic-schedule',
  reviewAttach: 'review-attach',
}

/** Rules with one fixed message have their own text; the others (several possible reasons) show the API's. */
const OWN_TEXT: ReadonlySet<ReadinessRuleKey> = new Set(['request-details', 'service-coverage', 'clinic-schedule', 'company-requirements', 'remarks-length'])

/** A failed rule as a sentence: the screen's own text when it has one, else the API's message. */
export function failedRuleText(rule: ReadinessRule): string {
  return OWN_TEXT.has(rule.key) ? t(`medicalRequests.create.reviewAttach.readiness.failed.${rule.key}`) : (rule.message ?? '')
}
