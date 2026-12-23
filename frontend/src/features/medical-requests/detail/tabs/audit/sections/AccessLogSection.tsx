import { ScanEye } from 'lucide-react'
import { Pager } from '../../../../../../components/navigation/Pager.tsx'
import { Panel } from '../../../../../../components/Panel.tsx'
import { formatDate } from '../../../../create/format.ts'
import type { Loaded } from '../../../useRequestDetail.ts'
import { accessLine, auditText, formatAt, performerParts } from '../auditText.ts'
import { ACCESS_LOG_PAGE_SIZE, type AccessLogData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/** Lines shown before "Show all". */
const COLLAPSED_LINES = 5

type AccessLogSectionProps = {
  log: Loaded<AccessLogData>
  page: number
  expanded: boolean
  onPage: (page: number) => void
  onExpand: (expanded: boolean) => void
}

/**
 * Access Log (section 18.4), for viewers with ViewAccessLog only: who viewed, downloaded or changed the request, one line
 * per user, day and kind of action. The first few lines show; "Show all" pages through the rest, 10 a page.
 */
export function AccessLogSection({ log, page, expanded, onPage, onExpand }: AccessLogSectionProps) {
  const { state } = log
  const toggle =
    state.kind === 'loaded' && (state.value.total > COLLAPSED_LINES || page > 1) ? (
      <button type="button" className="button button--small" aria-expanded={expanded} onClick={() => onExpand(!expanded)}>
        {auditText(expanded ? 'accessLog.showLess' : 'accessLog.showAll')}
      </button>
    ) : undefined

  return (
    <Panel title={auditText('accessLog.title')} icon={<ScanEye size={18} aria-hidden="true" />} action={toggle}>
      {state.kind === 'loading' ? (
        <p className="audit-tab__muted" role="status">
          {auditText('loading')}
        </p>
      ) : state.kind !== 'loaded' ? (
        <SectionFailed onRetry={state.kind === 'error' ? log.retry : undefined} />
      ) : state.value.items.length === 0 ? (
        <p className="audit-tab__muted">{auditText('accessLog.empty')}</p>
      ) : (
        <>
          <ul className="audit-tab__access" aria-label={auditText('accessLog.caption')}>
            {(expanded ? state.value.items : state.value.items.slice(0, COLLAPSED_LINES)).map((group) => {
              const { name, role } = performerParts(group.user)
              return (
                <li key={`${group.date}|${name}|${group.action}`} className="audit-tab__access-line">
                  <span className="audit-tab__person">
                    <span className="audit-tab__person-name">{name}</span>
                    {role ? <span className="audit-tab__person-role">{role}</span> : null}
                  </span>
                  <span className="audit-tab__access-what">{accessLine(group)}</span>
                  <span className="audit-tab__access-when">
                    {auditText('accessLog.lastAt', { time: formatAt(group.lastAt) })}
                  </span>
                </li>
              )
            })}
          </ul>
          {expanded ? (
            <Pager
              page={page}
              hasMore={page * ACCESS_LOG_PAGE_SIZE < state.value.total}
              onPage={onPage}
              label={auditText('accessLog.pages')}
              previousText={auditText('table.previous')}
              nextText={auditText('table.next')}
              pageText={(current) => auditText('table.pageOf', { page: current, count: Math.max(1, Math.ceil(state.value.total / ACCESS_LOG_PAGE_SIZE)) })}
            />
          ) : null}
          {state.value.recordedFrom ? (
            <p className="audit-tab__note">{auditText('accessLog.recordedFrom', { date: formatDate(state.value.recordedFrom) })}</p>
          ) : null}
        </>
      )}
    </Panel>
  )
}
