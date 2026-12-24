import {
  Activity,
  BadgeCheck,
  CalendarClock,
  ClipboardCheck,
  Cog,
  Eye,
  FileText,
  Files,
  History,
  GitPullRequestArrow,
  MessageSquare,
  Stethoscope,
  Wallet,
  type LucideIcon,
} from 'lucide-react'
import type { DataColumn } from '../../../../../../components/data/DataTable.tsx'
import { FilterBar, type FilterBarTexts } from '../../../../../../components/data/FilterBar.tsx'
import { hasFilters } from '../../../../../../components/data/filterQuery.ts'
import { IconLabel } from '../../../../../../components/data/IconLabel.tsx'
import { PaginatedTable, type PaginatedTableTexts } from '../../../../../../components/data/PaginatedTable.tsx'
import { ChannelBadge } from '../../../../../../components/feedback/ChannelBadge.tsx'
import { Panel } from '../../../../../../components/Panel.tsx'
import { dt } from '../../../detailText.ts'
import {
  auditText,
  categoryLabel,
  channelLabel,
  eventDetail,
  eventLabel,
  formatAt,
  onBehalfOfText,
  performerParts,
} from '../auditText.ts'
import type { AuditEventsState } from '../useAuditTrail.ts'
import { AUDIT_CATEGORIES, AUDIT_PAGE_SIZE, type AuditEvent } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/** One icon per category (A2); a category this screen doesn't know yet gets a plain one. */
const CATEGORY_ICONS: Record<string, LucideIcon> = {
  Request: FileText,
  Approval: BadgeCheck,
  Scheduling: CalendarClock,
  Examination: Stethoscope,
  Results: ClipboardCheck,
  Documents: Files,
  Cost: Wallet,
  Communication: MessageSquare,
  Actions: GitPullRequestArrow,
  Access: Eye,
  System: Cog,
}

function filterTexts(): FilterBarTexts {
  return {
    label: auditText('filters.label'),
    category: auditText('filters.category'),
    allCategories: auditText('filters.allCategories'),
    from: auditText('filters.from'),
    to: auditText('filters.to'),
    search: auditText('filters.search'),
    searchPlaceholder: auditText('filters.searchPlaceholder'),
    clearSearch: auditText('filters.clearSearch'),
    clearFilters: auditText('filters.clearFilters'),
  }
}

function tableTexts(): PaginatedTableTexts {
  return {
    pages: auditText('table.pages'),
    previous: auditText('table.previous'),
    next: auditText('table.next'),
    pageOf: (page, count) => auditText('table.pageOf', { page, count }),
    showing: (from, to, total) => auditText('table.showing', { from, to, total }),
  }
}

function columns(): DataColumn<AuditEvent>[] {
  return [
    {
      id: 'occurredAt',
      header: auditText('table.columns.occurredAt'),
      cell: (row) => <time dateTime={row.occurredAt}>{formatAt(row.occurredAt)}</time>,
      className: 'audit-tab__when',
    },
    {
      id: 'action',
      header: auditText('table.columns.action'),
      primary: true,
      cell: (row) => {
        const Icon = CATEGORY_ICONS[row.category] ?? Activity
        return (
          <IconLabel
            icon={<Icon size={16} aria-hidden="true" />}
            label={eventLabel(row)}
            secondary={row.backfilled ? <span title={auditText('table.backfilledHint')}>{auditText('table.backfilled')}</span> : categoryLabel(row.category)}
          />
        )
      },
    },
    { id: 'details', header: auditText('table.columns.details'), cell: (row) => eventDetail(row), className: 'audit-tab__details' },
    {
      id: 'performedBy',
      header: auditText('table.columns.performedBy'),
      cell: (row) => {
        const { name, role } = performerParts(row.performedBy)
        return (
          <span className="audit-tab__person">
            <span className="audit-tab__person-name">{name}</span>
            {role ? <span className="audit-tab__person-role">{role}</span> : null}
          </span>
        )
      },
    },
    {
      id: 'channel',
      header: auditText('table.columns.channel'),
      cell: (row) => <ChannelBadge channel={row.channel} label={channelLabel(row.channel)} detail={onBehalfOfText(row.onBehalfOf) ?? undefined} />,
    },
  ]
}

/**
 * The event list (section 18.2): filters by category, date range and search, all applied by the server and kept in the
 * address; newest first, 25 a page. The rows are what the server rendered for this viewer: clinical rows it may not read
 * arrive with their generic text, and cost and access rows don't arrive at all without their permission.
 */
export function AuditTrailTableSection({ events }: { events: AuditEventsState }) {
  const { state, busy, filters, setFilters, dropped } = events
  // The server's list decides the categories; before it arrives, the full list keeps the select stable.
  const allowed = state.kind === 'loaded' ? state.value.categories : AUDIT_CATEGORIES
  const categories = allowed.map((category) => ({ value: category, label: categoryLabel(category) }))

  return (
    <Panel title={auditText('title')} icon={<History size={18} aria-hidden="true" />} className="audit-tab__trail">
      <p className="audit-tab__subtitle">{auditText('subtitle')}</p>
      <FilterBar value={filters} onChange={setFilters} categories={categories} texts={filterTexts()} disabled={state.kind !== 'loaded'} />
      {dropped ? (
        <p className="audit-tab__note" role="status">
          {auditText('filters.dropped')}
        </p>
      ) : null}
      {state.kind === 'loading' ? (
        <p className="request-detail__status" role="status">
          {auditText('loading')}
        </p>
      ) : state.kind !== 'loaded' ? (
        <SectionFailed
          message={state.kind === 'error' ? auditText('loadFailed', { message: state.message }) : state.kind === 'not-found' ? dt('problems.notFound') : dt('problems.forbidden')}
          onRetry={state.kind === 'error' ? events.retry : undefined}
        />
      ) : (
        <PaginatedTable
          rows={state.value.items}
          columns={columns()}
          rowKey={(row) => row.id}
          caption={auditText('table.caption')}
          page={state.value.page}
          pageSize={state.value.pageSize || AUDIT_PAGE_SIZE}
          total={state.value.total}
          onPage={(page) => setFilters({ ...filters, page })}
          texts={tableTexts()}
          empty={<p className="audit-tab__muted">{auditText(hasFilters(filters) ? 'table.emptyFiltered' : 'table.empty')}</p>}
          busy={busy}
        />
      )}
    </Panel>
  )
}
