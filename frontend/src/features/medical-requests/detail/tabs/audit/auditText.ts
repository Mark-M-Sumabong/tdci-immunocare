import { hasText, t } from '../../../../../i18n/i18n.ts'
import { formatMoney } from '../../../../../utils/money.ts'
import { formatDate, formatMoment, formatTime } from '../../../create/format.ts'
import { dt } from '../../detailText.ts'
import type { AccessLogGroup, AuditEvent, OnBehalfOf, Performer, RequestVersion } from './types.ts'

/** A text under `medicalRequests.detail.audit.*`. */
export function auditText(key: string, options?: Record<string, unknown>): string {
  return dt(`audit.${key}`, options)
}

const has = (key: string) => hasText(`medicalRequests.detail.audit.${key}`)

const GENERIC_SUFFIX = '.generic'

/** A category's name; one this screen doesn't know yet is shown as sent. */
export function categoryLabel(category: string): string {
  return has(`categories.${category}`) ? auditText(`categories.${category}`) : category
}

/** The action's label ("Results recorded"); a code this screen doesn't know gets "Other activity". */
export function eventLabel(event: Pick<AuditEvent, 'labelKey'>): string {
  return has(`events.${event.labelKey}.label`) ? auditText(`events.${event.labelKey}.label`) : auditText('events.unknown.label')
}

/**
 * The row's details for this viewer (A2). A `.generic` detail key, sent for clinical rows the viewer may not read,
 * always gets the generic text, whatever `params` holds. Otherwise the template is filled with the server's display
 * values, formatted here (dates, times, field names, amounts); a variant (`detail_brief`, …) is used when an optional
 * value is absent, so no row ever shows an empty placeholder.
 */
export function eventDetail(event: Pick<AuditEvent, 'labelKey' | 'detailKey' | 'params'>): string {
  if (event.detailKey.endsWith(GENERIC_SUFFIX)) {
    const code = event.detailKey.slice(0, -GENERIC_SUFFIX.length)
    return has(`events.${code}.generic`) ? auditText(`events.${code}.generic`) : auditText('events.unknown.detail')
  }
  const code = event.detailKey
  if (!has(`events.${code}.detail`)) {
    return auditText('events.unknown.detail')
  }
  const values = displayValues(code, event.params)
  return auditText(`events.${code}.detail`, { ...values, context: variant(code, values) })
}

/** Which form of the detail fits the values present. */
function variant(code: string, values: Record<string, string>): string | undefined {
  const missing = (...names: string[]) => names.some((name) => !values[name])
  switch (code) {
    case 'request.cancelled':
    case 'results.corrected':
    case 'document.rejected':
    case 'schedule.rescheduled':
      return missing('reason') ? 'brief' : undefined
    case 'request.finalized':
      return missing('clearance') ? 'brief' : undefined
    case 'document.uploaded':
      return missing('stage') ? 'brief' : undefined
    case 'access.request-viewed':
      return missing('part') ? 'brief' : undefined
    case 'access.refused':
      return missing('command', 'code') ? 'brief' : undefined
    case 'approval.rejected':
      return values.hasReason === 'true' ? 'reason' : undefined
    case 'examination.progress':
      return values.waiveReasons ? 'reasons' : Number(values.waived) > 0 ? 'waived' : undefined
    case 'document.applicability-set':
      return values.applies === 'false' ? 'notRequired' : undefined
    case 'communication.thread-created':
      return values.sensitivity === 'Clinical' ? 'clinical' : undefined
    case 'communication.message-posted':
    case 'communication.message-edited':
      return values.extras ? 'extras' : undefined
    case 'communication.message-recorded':
      return missing('source') ? 'brief' : undefined
    case 'communication.note-item-created':
      return values.origin === 'from-message' ? 'fromMessage' : undefined
    case 'change-request.submitted':
    case 'change-request.withdrawn':
    case 'change-request.applied':
    case 'change-request.step-approved':
    case 'change-request.step-rejected':
    case 'change-request.step-acknowledged':
      return missing('kind') ? 'brief' : undefined
    case 'assignment.changed':
      return values.change || undefined
    default:
      return undefined
  }
}

/** The server's display values, formatted for the screen; an empty value stays empty (the variant leaves it out). */
function displayValues(code: string, params: Readonly<Record<string, string>>): Record<string, string> {
  const values: Record<string, string> = {}
  for (const [name, value] of Object.entries(params)) {
    values[name] = value ? formatValue(code, name, value) : ''
  }
  if (params.amount && params.currency) {
    values.total = formatMoney({ amount: params.amount, currency: params.currency })
  }
  if (code.startsWith('communication.')) {
    Object.assign(values, communicationValues(code, params))
  }
  // A placeholder the server left empty (e.g. a clinic that was removed) shows a dash, never "{{clinic}}".
  for (const name of ['clinic', 'fromClinic', 'toClinic', 'documentType', 'date', 'time', 'fromDate', 'toDate', 'toTime', 'number', 'fields', 'total']) {
    if (!values[name]) {
      values[name] = auditText('none')
    }
  }
  return values
}

function formatValue(code: string, name: string, value: string): string {
  switch (name) {
    case 'date':
    case 'fromDate':
    case 'toDate':
      return /^\d{4}-\d{2}-\d{2}$/.test(value) ? formatDate(value) : value
    case 'time':
    case 'toTime':
      return /^\d{2}:\d{2}/.test(value) ? formatTime(value.slice(0, 5)) : value
    case 'fields':
      return fieldList(value.split(','))
    case 'clearance':
      return hasText(`medicalRequests.detail.clearance.${value}`) ? t(`medicalRequests.detail.clearance.${value}`) : value
    case 'kind':
      return kindText(code, value)
    case 'stage':
      return hasText(`medicalRequests.detail.overview.stageDocuments.stage.${value}`) ? t(`medicalRequests.detail.overview.stageDocuments.stage.${value}`) : value
    case 'reason':
      // A cost estimate's reason is a code; every other reason arrives as its label.
      return code === 'cost.estimated' && has(`estimateReasons.${value}`) ? auditText(`estimateReasons.${value}`) : value
    default:
      return value
  }
}

/** The groups of `kind` words by the start of the code; a kind this screen doesn't know is shown as sent. */
const KIND_GROUPS: readonly (readonly [string, string])[] = [
  ['change-request.', 'changeKinds'],
  ['reminder.', 'reminderKinds'],
  ['link.', 'linkKinds'],
]

function kindText(code: string, value: string): string {
  const group = KIND_GROUPS.find(([start]) => code.startsWith(start))?.[1]
  return group && has(`${group}.${value}`) ? auditText(`${group}.${value}`) : value
}

/**
 * The Part B rows' values as words: the audience, the item kind, the changes made ("renamed and closed"), the source
 * of a recorded message, and the files and mentions of a message ("2 files, 1 mention"). Codes this screen doesn't
 * know are shown as sent.
 */
function communicationValues(code: string, params: Readonly<Record<string, string>>): Record<string, string> {
  const word = (group: string, value: string) => (has(`communication.${group}.${value}`) ? auditText(`communication.${group}.${value}`) : value)
  const list = (words: string[]) => new Intl.ListFormat('en', { style: 'long', type: 'conjunction' }).format(words)
  const values: Record<string, string> = {}
  if (params.audience) {
    values.audience = word('audiences', params.audience)
  }
  if (params.kind) {
    values.kind = word('kinds', params.kind)
  }
  if (params.source) {
    values.source = has(`channels.sources.${params.source}`) ? auditText(`channels.sources.${params.source}`) : params.source
  }
  if (params.change) {
    const group = code === 'communication.note-item-updated' ? 'noteChanges' : 'threadChanges'
    const changes = params.change.split(',').filter((change) => change.length > 0)
    // A note's origin ("direct" or "from-message") travels in `change` too; it picks the variant, it isn't a change.
    if (code === 'communication.note-item-created') {
      values.origin = params.change
      values.change = ''
    } else {
      values.change = list(changes.map((change) => word(group, change)))
    }
  }
  const files = Number(params.attachments ?? 0)
  const mentions = Number(params.mentions ?? 0)
  const extras = [
    files > 0 ? auditText('communication.files', { count: files }) : null,
    mentions > 0 ? auditText('communication.mentions', { count: mentions }) : null,
  ].filter((part): part is string => part !== null)
  values.extras = extras.join(', ')
  return values
}

/** "priority and remarks": field keys as words, in the order sent; a key this screen doesn't know is shown as sent. */
export function fieldList(keys: readonly string[]): string {
  const words = keys.filter((key) => key.length > 0).map((key) => (has(`fields.${key}`) ? auditText(`fields.${key}`) : key))
  return new Intl.ListFormat('en', { style: 'long', type: 'conjunction' }).format(words)
}

/** "Ana Reyes" and "Crewing Coordinator", or "System" for automated actions. */
export function performerParts(performer: Performer): { name: string; role: string | null } {
  if (performer.kind === 'System' || !performer.name) {
    return { name: auditText('table.system'), role: null }
  }
  return { name: performer.name, role: performer.roles.length > 0 ? performer.roles.join(', ') : null }
}

/** A channel's name; one this screen doesn't know yet is shown as sent. */
export function channelLabel(channel: string): string {
  return has(`channels.${channel}`) ? auditText(`channels.${channel}`) : channel
}

/** "Recorded on behalf of Dr. Cruz via Phone" (Part B), or null for a row done by the user themselves. */
export function onBehalfOfText(onBehalfOf: OnBehalfOf | null): string | null {
  if (!onBehalfOf) {
    return null
  }
  if (!onBehalfOf.source) {
    return auditText('channels.onBehalfOfNoSource', { name: onBehalfOf.name })
  }
  const source = has(`channels.sources.${onBehalfOf.source}`) ? auditText(`channels.sources.${onBehalfOf.source}`) : onBehalfOf.source
  return auditText('channels.onBehalfOf', { name: onBehalfOf.name, source })
}

/** A version's "Changes / Updates" text. */
export function versionChanges(version: Pick<RequestVersion, 'changeKey' | 'fields'>): string {
  const key = has(`versions.${version.changeKey}`) ? version.changeKey : 'unknown'
  return auditText(`versions.${key}`, { fields: fieldList(version.fields) })
}

/** "Viewed · 3 times". */
export function accessLine(group: Pick<AccessLogGroup, 'action' | 'count'>): string {
  const action = has(`accessLog.actions.${group.action}`) ? auditText(`accessLog.actions.${group.action}`) : group.action
  return auditText('accessLog.line', { action, count: auditText('accessLog.times', { count: group.count }) })
}

/** A moment on the viewer's clock, as the other tabs show it. */
export function formatAt(iso: string): string {
  return formatMoment(iso)
}
