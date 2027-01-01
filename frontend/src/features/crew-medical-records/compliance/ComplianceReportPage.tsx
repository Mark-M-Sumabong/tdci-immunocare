import { FileBarChart } from 'lucide-react'
import { useEffect, useMemo, useState } from 'react'
import { useSession } from '../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { appPaths, navigate, onAddressChange } from '../../../routes/appRoute.ts'
import { formatDate } from '../../../utils/format.ts'
import { saveBlob } from '../../../utils/saveBlob.ts'
import { describeProblem } from '../../medical-requests/services/http.ts'
import { localToday } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { recordRights } from '../hub/recordRights.ts'
import { ht, rt } from '../hub/recordsText.ts'
import { apiComplianceServices, type ComplianceServices } from '../services/index.ts'
import { AtRiskRecordsTable } from './AtRiskRecordsTable.tsx'
import { CertificateStatusBars } from './CertificateStatusBars.tsx'
import { ComplianceByVesselTable } from './ComplianceByVesselTable.tsx'
import { ComplianceInsightsCard } from './ComplianceInsightsCard.tsx'
import { queryOf, readComplianceQuery, resetQuery, scopeOf, writeComplianceQuery, type ComplianceQuery } from './complianceQuery.ts'
import { ct, scopeText } from './complianceText.ts'
import { ComplianceTiles } from './ComplianceTiles.tsx'
import { CrewComplianceDetailCard } from './CrewComplianceDetailCard.tsx'
import { NextReviewBanner } from './NextReviewBanner.tsx'
import { OverallComplianceDonut } from './OverallComplianceDonut.tsx'
import { ReportActions } from './ReportActions.tsx'
import { ReportFilters } from './ReportFilters.tsx'
import { ScheduleReviewDialog } from './ScheduleReviewDialog.tsx'
import { ShareReportDialog } from './ShareReportDialog.tsx'
import { AT_RISK_PAGE_SIZE, type ReviewTask } from './types.ts'
import '../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../hub/CrewMedicalRecordsPage.css'
import './ComplianceReportPage.css'

type ComplianceReportPageProps = {
  /** Starts a medical request that renews the crew member's record. */
  onRequestRenewal: (crewId: number) => void
  services?: ComplianceServices
}

type Message = { kind: 'working' | 'done' | 'failed'; text: string } | null

/** The id of a shared report in the address, until its filters are loaded. */
const readShared = () => {
  const id = new URLSearchParams(window.location.search).get('shared') ?? ''
  return /^[1-9]\d{0,8}$/.test(id) ? Number(id) : null
}

/**
 * `/crew-medical-records/compliance`: the Compliance Report (docs/architecture/crew-medical-records.md, Module A2). The
 * filters, the list's page and the chosen crew member live in the address. Readiness only, for everyone.
 */
export function ComplianceReportPage({ onRequestRenewal, services = apiComplianceServices }: ComplianceReportPageProps) {
  const { user } = useSession()
  const rights = useMemo(() => recordRights(user.permissions), [user.permissions])
  const today = localToday()
  const [query, setQuery] = useState<ComplianceQuery>(() => readComplianceQuery(window.location.search, today))
  const [shared, setShared] = useState(readShared)
  const [dialog, setDialog] = useState<'share' | 'schedule' | null>(null)
  const [message, setMessage] = useState<Message>(null)
  // Goes up when a review changed.
  const [reviewsVersion, setReviewsVersion] = useState(0)

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    if (shared !== null) return
    const search = writeComplianceQuery(query)
    window.history.replaceState(null, '', `${appPaths.crewCompliance}${search ? `?${search}` : ''}`)
  }, [query, shared])

  // A notice in the bell, opened while the page is.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname.startsWith(appPaths.crewCompliance)) {
          setShared(readShared())
          setQuery(readComplianceQuery(window.location.search, localToday()))
        }
      }),
    [],
  )

  useEffect(() => {
    if (shared === null) return
    const loading = new AbortController()
    services.compliance.shared(shared, loading.signal).then(
      (scope) => {
        if (loading.signal.aborted) return
        setQuery(queryOf(scope, localToday()))
        setShared(null)
      },
      () => {
        if (loading.signal.aborted) return
        setMessage({ kind: 'failed', text: ct('sharedFailed') })
        setShared(null)
      },
    )
    return () => loading.abort()
  }, [shared, services.compliance])

  // Another report: the chosen crew member may not be in it.
  const filter = (patch: Partial<ComplianceQuery>) => {
    setQuery((current) => ({ ...current, page: 1, crewId: null, ...patch }))
    setMessage(null)
  }

  const scope = scopeOf(query, today)
  const options = useKept('options', (signal) => services.compliance.filterOptions(signal))
  const report = useKept(JSON.stringify(scope), (signal) => services.compliance.report(scope, signal))
  const atRisk = useKept(JSON.stringify([scope, query.page]), (signal) => services.compliance.atRisk(scope, query.page, AT_RISK_PAGE_SIZE, signal))
  const reviews = useKept(`reviews-${reviewsVersion}`, (signal) => services.reviews.list(signal))

  const pageCount = atRisk.value ? Math.max(1, Math.ceil(atRisk.value.total / atRisk.value.pageSize)) : 1
  // A page past the end (an old link, or fewer rows now): the last one that has rows.
  if (atRisk.value && !atRisk.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  const run = async (working: string, work: () => Promise<string>) => {
    setMessage({ kind: 'working', text: working })
    try {
      setMessage({ kind: 'done', text: await work() })
    } catch (error) {
      setMessage({ kind: 'failed', text: ct('actions.failed', { message: describeProblem(error) }) })
    }
  }
  const save = (kind: 'pdf' | 'csv') =>
    run(ct('actions.working'), async () => {
      const { blob, fileName } = await services.exports[kind](scope)
      saveBlob(blob, fileName)
      return ct('actions.done', { name: fileName })
    })
  const closeReview = (review: ReviewTask, how: 'complete' | 'cancel') =>
    run(ht('actions.working'), async () => {
      try {
        await services.reviews.close(review.id, how, review.version)
      } finally {
        // Also after a refusal: somebody else may have closed it.
        setReviewsVersion((current) => current + 1)
      }
      return ct(how === 'complete' ? 'review.done' : 'review.dropped')
    })

  const { value } = report
  const filters = scopeText(query, options.value)
  const next = reviews.value?.next ?? null
  const renew = rights.createRequest ? onRequestRenewal : undefined
  const working = message?.kind === 'working'
  return (
    <div className="hub records compliance">
      <div>
        <PageHeader
          title={ct('title')}
          icon={<FileBarChart size={24} aria-hidden="true" />}
          breadcrumbs={[
            { id: 'records', label: ht('title'), href: appPaths.crewRecords },
            { id: 'report', label: ct('title') },
          ]}
          breadcrumbLabel={ct('breadcrumb')}
          onNavigate={navigate}
          actions={
            <ReportActions
              rights={rights}
              busy={working}
              disabled={!value || report.busy}
              onExport={(kind) => void save(kind)}
              onPrint={() => window.print()}
              onShare={() => setDialog('share')}
              onSchedule={() => setDialog('schedule')}
            />
          }
        />
        <p className="hub__subtitle">{ct('subtitle')}</p>
        <div role="status" className="print-hidden">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>
        {next ? <NextReviewBanner review={next} busy={working} onShow={() => setQuery(queryOf(next.scope, today))} onClose={(how) => void closeReview(next, how)} /> : null}
        <ReportFilters
          query={query}
          today={today}
          shown={value}
          options={options.value}
          optionsError={options.error !== null}
          onChange={filter}
          onReset={() => filter(resetQuery(today))}
        />
        {filters ? <p className="print-only">{ct('filters.print', { filters })}</p> : null}
        {report.error ? (
          <InfoCallout tone="danger" title={ct('loadFailed')}>
            <p>{report.error}</p>
            <button type="button" className="button button--small" onClick={report.retry}>
              {rt('retry')}
            </button>
          </InfoCallout>
        ) : !value ? (
          <p role="status">{ct('loading')}</p>
        ) : (
          <>
            <ComplianceTiles report={value} busy={report.busy} />
            <p className="hub__muted records__as-of">
              {ct('asOf', { today: formatDate(value.today), to: formatDate(value.to), previous: formatDate(value.previousTo) })} {ct('basis')}
            </p>
            <div className="records__cards">
              <OverallComplianceDonut report={value} />
              <CertificateStatusBars certificates={value.certificates} />
              <ComplianceInsightsCard report={value} onShow={query.category ? undefined : (category) => filter({ category })} />
            </div>
            <ComplianceByVesselTable vessels={value.vessels} total={value.vesselTotal} />
          </>
        )}
        <div className="compliance__lists">
          <AtRiskRecordsTable
            list={atRisk}
            openId={query.crewId}
            onOpen={(crewId) => setQuery({ ...query, crewId })}
            onPage={(page) => setQuery({ ...query, page })}
            onRequestRenewal={renew}
          />
          <CrewComplianceDetailCard crewId={query.crewId} service={services.compliance} onClose={() => setQuery({ ...query, crewId: null })} onRequestRenewal={renew} />
        </div>
      </div>
      {dialog === 'share' ? (
        <ShareReportDialog
          scope={scope}
          scopeText={filters}
          service={services.compliance}
          onClose={() => setDialog(null)}
          onShared={(count) => {
            setDialog(null)
            setMessage({ kind: 'done', text: ct('share.done', { count }) })
          }}
        />
      ) : null}
      {dialog === 'schedule' ? (
        <ScheduleReviewDialog
          scope={scope}
          scopeText={filters}
          today={today}
          service={services.reviews}
          onClose={() => setDialog(null)}
          onScheduled={() => {
            setDialog(null)
            setReviewsVersion((current) => current + 1)
            setMessage({ kind: 'done', text: ct('review.scheduled') })
          }}
        />
      ) : null}
    </div>
  )
}
