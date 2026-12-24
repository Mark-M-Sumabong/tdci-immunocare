import { TriangleAlert } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { PillRadioGroup } from '../../../../../components/form/PillRadioGroup.tsx'
import { SelectField } from '../../../../../components/form/SelectField.tsx'
import { SelectableCardGroup } from '../../../../../components/form/SelectableCardGroup.tsx'
import { TextareaWithCounter } from '../../../../../components/form/TextareaWithCounter.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import type { RequestDetail } from '../../../types/requestDetail.ts'
import { st } from '../../scheduleDialogShared.ts'
import { DraftCallout } from '../DraftCallout.tsx'
import { at } from '../actionText.ts'
import { ImpactCard, RecipientsCard, WorkflowCard } from './EscalationCards.tsx'
import { PRIORITIES, SUMMARY_MAX, delayText, levelName } from './escalationForm.ts'
import type { EscalateState } from './useEscalate.ts'

/** Level, priority, reason and summary, with who would be told, by when, and what is at risk. */
export function EscalateForm({ detail, escalate }: { detail: RequestDetail; escalate: EscalateState }) {
  const { source, form, errors } = escalate
  if (!source || !form) {
    return null
  }
  const { levels, impact } = source.preview
  const level = levels.find((candidate) => candidate.level === form.level)
  const busy = escalate.busy !== null
  return (
    <>
      {source.draft ? <DraftCallout createdAt={source.draft.createdAt} busy={busy} onDiscard={escalate.discardDraft} /> : null}

      <Panel title={at('escalate.details.title')} icon={<TriangleAlert size={18} aria-hidden="true" />}>
        <div className="edit-form">
          {levels.length === 0 ? (
            <InfoCallout tone="warning">
              <p>{at('escalate.details.noLevels')}</p>
            </InfoCallout>
          ) : (
            <SelectableCardGroup
              name="escalate-level"
              label={at('escalate.details.level')}
              columns={3}
              options={levels.map((option) => ({
                value: String(option.level),
                label: levelName(option.level, option.recipient.label),
                description: option.canReceive ? at('escalate.details.responds', { count: option.responseWorkingHours }) : at('escalate.details.nobody'),
                disabled: !option.canReceive,
              }))}
              value={form.level === null ? null : String(form.level)}
              onChange={(value) => escalate.change({ level: Number(value) })}
              required
              requiredText={st('required')}
              error={errors.level}
              disabled={busy}
            />
          )}
          <PillRadioGroup
            name="escalate-priority"
            className={`escalation__priority escalation__priority--${form.priority.toLowerCase()}`}
            label={at('escalate.details.priority')}
            options={PRIORITIES.map((priority) => ({ value: priority, label: at(`escalate.priorities.${priority}`) }))}
            value={form.priority}
            onChange={(priority) => escalate.change({ priority })}
            error={errors.priority}
            disabled={busy}
          />
          <SelectField
            id="escalate-reasonCode"
            label={at('escalate.details.reason')}
            placeholder={at('reschedule.details.reasonPlaceholder')}
            options={source.reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
            value={form.reasonCode}
            onChange={(reasonCode) => escalate.change({ reasonCode })}
            required
            requiredText={st('required')}
            error={errors.reasonCode}
            disabled={busy}
          />
          <KeyValueList rows={[{ id: 'impact', label: at('escalate.details.slaImpact'), value: delayText(impact) }]} />
          <TextareaWithCounter
            id="escalate-reasonText"
            label={at('escalate.details.summary')}
            value={form.reasonText}
            onChange={(reasonText) => escalate.change({ reasonText })}
            maxLength={SUMMARY_MAX}
            required
            requiredText={st('required')}
            hint={at('escalate.details.summaryHint')}
            error={errors.reasonText}
            disabled={busy}
            formatCount={(used, max) => st('count', { used, max })}
            formatRemaining={(count) => st('remaining', { count })}
          />
        </div>
      </Panel>

      <WorkflowCard milestones={detail.milestones} change={null} />
      <ImpactCard impact={impact} />
      {level ? <RecipientsCard recipient={level.recipient} cc={level.cc} dueAt={level.dueAt} submitted={false} /> : null}
    </>
  )
}
