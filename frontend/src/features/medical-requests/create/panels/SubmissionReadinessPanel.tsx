import { useEffect } from 'react'
import { ClipboardCheck, RotateCcw } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist, type ChecklistStatus, type StatusChecklistItem } from '../../../../components/StatusChecklist.tsx'
import { t } from '../../../../i18n/i18n.ts'
import type { Readiness, ReadinessRule, ReadinessRuleKey, ReadinessStep } from '../../types/medicalRequest.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'
import type { StepProps } from '../wizard/wizardConfig.ts'

/** The wizard step that fixes a rule (the ids of wizardConfig.ts). */
const STEP_IDS: Record<ReadinessStep, string> = {
  requestDetails: 'request-details',
  serviceCoverage: 'service-coverage',
  clinicSchedule: 'clinic-schedule',
  reviewAttach: 'review-attach',
}

/** The checklist's lines, in the mockup's order, and the rules each one combines (section 13.9). */
const LINES: readonly { id: string; keys: readonly ReadinessRuleKey[]; alwaysShown: boolean }[] = [
  { id: 'details', keys: ['request-details', 'service-coverage', 'clinic-schedule'], alwaysShown: true },
  { id: 'clinic', keys: ['clinic-active'], alwaysShown: true },
  { id: 'documents', keys: ['required-documents'], alwaysShown: true },
  { id: 'schedule', keys: ['slot-available'], alwaysShown: true },
  { id: 'company', keys: ['company-requirements'], alwaysShown: true },
  // Shown only when it fails.
  { id: 'remarks', keys: ['remarks-length'], alwaysShown: false },
]

/** Rules with one fixed message have their own text; the others (several possible reasons) show the API's. */
const OWN_TEXT: ReadonlySet<ReadinessRuleKey> = new Set(['request-details', 'service-coverage', 'clinic-schedule', 'company-requirements', 'remarks-length'])

/**
 * "Submission Readiness" (Step 4's rail panel): the rules-based check of the saved draft that decides whether Next
 * may go on to Step 5, with an Edit link to the step that fixes each failed line. It is asked again after every file
 * change and every save (TODO(compliance-rules): "company" checks the company's own package and coverage rules; there
 * is no STCW data).
 */
export function SubmissionReadinessPanel({ goToStep }: StepProps) {
  const { reviewAttach } = useMedicalRequestForm()
  const { open, readiness, required, documentTypes, checking, checkError } = reviewAttach

  useEffect(() => open(), [open])

  const missingNames = (rule: ReadinessRule) =>
    (rule.missing ?? [])
      .map((code) => required?.missing.find((m) => m.code === code)?.name ?? documentTypes.find((d) => d.code === code)?.name ?? code)
      .join(', ')

  const ruleText = (rule: ReadinessRule) =>
    rule.key === 'required-documents'
      ? t('medicalRequests.create.reviewAttach.readiness.missingDocuments', { names: missingNames(rule) })
      : OWN_TEXT.has(rule.key)
        ? t(`medicalRequests.create.reviewAttach.readiness.failed.${rule.key}`)
        : (rule.message ?? '')

  const items = (current: Readiness | null): StatusChecklistItem[] =>
    LINES.flatMap(({ id, keys, alwaysShown }) => {
      const rules = current?.rules.filter((rule) => keys.includes(rule.key)) ?? []
      const failed = rules.filter((rule) => !rule.passed)
      if (!alwaysShown && failed.length === 0) {
        return []
      }
      const status: ChecklistStatus = current === null || rules.length === 0 ? 'pending' : failed.length > 0 ? 'failed' : 'passed'
      const documents = rules.find((rule) => rule.key === 'required-documents')
      const label =
        id === 'documents' && documents?.required !== undefined
          ? t('medicalRequests.create.reviewAttach.readiness.lines.documentsCount', { attached: documents.attached ?? 0, required: documents.required })
          : t(`medicalRequests.create.reviewAttach.readiness.lines.${id}`)
      // The first failed rule's step, unless that is Step 4 itself (the fix is on screen).
      const fixStep = failed.map((rule) => STEP_IDS[rule.step]).find((step) => step !== STEP_IDS.reviewAttach)
      return [
        {
          id,
          label,
          status,
          detail: failed.length > 0 ? failed.map(ruleText).join(' ') : undefined,
          action: fixStep ? (
            <button
              type="button"
              className="review-attach__link"
              onClick={() => goToStep(fixStep)}
              aria-label={t('medicalRequests.create.reviewAttach.readiness.fix', { line: label })}
            >
              {t('medicalRequests.create.reviewAttach.review.edit')}
            </button>
          ) : undefined,
        },
      ]
    })

  const failedCount = readiness?.rules.filter((rule) => !rule.passed).length ?? 0

  return (
    <Panel
      title={t('medicalRequests.create.reviewAttach.readiness.title')}
      icon={<ClipboardCheck size={16} aria-hidden="true" />}
      className="submission-readiness"
    >
      <div aria-live="polite">
        {readiness === null ? (
          <p className="ai-assist__empty">
            {checkError
              ? t('medicalRequests.create.reviewAttach.readiness.failedToCheck', { message: checkError })
              : t('medicalRequests.create.reviewAttach.readiness.checking')}
          </p>
        ) : (
          <p className={`submission-readiness__verdict submission-readiness__verdict--${readiness.ready ? 'ready' : 'not-ready'}`}>
            {readiness.ready
              ? t('medicalRequests.create.reviewAttach.readiness.ready')
              : t('medicalRequests.create.reviewAttach.readiness.notReady', { count: failedCount })}
          </p>
        )}
        {checking && readiness !== null ? <p className="ai-assist__basis">{t('medicalRequests.create.reviewAttach.readiness.rechecking')}</p> : null}
      </div>
      <StatusChecklist
        className="submission-readiness__checks"
        label={t('medicalRequests.create.reviewAttach.readiness.title')}
        items={items(readiness)}
        statusText={{
          passed: t('medicalRequests.create.reviewAttach.readiness.passed'),
          failed: t('medicalRequests.create.reviewAttach.readiness.notPassed'),
          pending: t('medicalRequests.create.reviewAttach.readiness.pending'),
        }}
      />
      {checkError && readiness === null ? (
        <button type="button" className="button button--small submission-readiness__retry" onClick={reviewAttach.recheck}>
          <RotateCcw size={14} aria-hidden="true" />
          {t('medicalRequests.create.reviewAttach.readiness.retry')}
        </button>
      ) : null}
      <p className="ai-assist__basis">{t('medicalRequests.create.reviewAttach.readiness.basis')}</p>
    </Panel>
  )
}
