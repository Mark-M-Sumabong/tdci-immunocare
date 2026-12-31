import { ArrowLeft, Download, FileBadge, FileHeart, Printer, Share2 } from 'lucide-react'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useSession } from '../../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { KeyValueCard } from '../../../../components/layout/KeyValueCard.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { saveBlob } from '../../../../utils/saveBlob.ts'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import { recordRights } from '../../hub/recordRights.ts'
import { ht, rt } from '../../hub/recordsText.ts'
import { apiMedicalSummaryServices, type MedicalSummaryServices } from '../../services/index.ts'
import { ShareSummaryDialog } from './ShareSummaryDialog.tsx'
import { readMade } from './summaryForm.ts'
import { SummaryReport } from './SummaryReport.tsx'
import { st, summaryProblem } from './summaryText.ts'
import type { MedicalSummary, SummaryFormat } from './types.ts'
import '../../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../../create/CreateMedicalRecordWizard.css'
import '../../hub/CrewMedicalRecordsPage.css'
import './medicalSummary.css'

type Message = { kind: 'done' | 'failed'; text: string } | null

/**
 * `/crew-medical-records/summaries/{id}` (E4): a saved summary, as the record was when it was generated. Each reader
 * gets their own access level. Straight after generating it also does what the setup's output format asked for.
 */
export function SummaryResultPage({ id, services = apiMedicalSummaryServices }: { id: number; services?: MedicalSummaryServices }) {
  const [version, setVersion] = useState(0)
  const loaded = useKept(`summary-${version}`, (signal) => services.summaries.get(id, signal))
  const [made] = useState(() => readMade(window.location.search))
  // Once only: a reload or a copied address just opens the summary.
  useEffect(() => {
    if (made) window.history.replaceState(null, '', appPaths.crewSummary(id))
  }, [made, id])
  const summary = loaded.value
  const title = summary ? st('pageTitle', { number: summary.number }) : st('result')
  return (
    <div className="hub">
      <PageHeader
        title={title}
        icon={<FileHeart size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'hub', label: ht('title'), href: appPaths.crewRecords },
          { id: 'summary', label: title },
        ]}
        breadcrumbLabel={st('breadcrumb')}
        onNavigate={navigate}
      />
      {loaded.error ? (
        <InfoCallout tone="danger" title={st('resultFailed')}>
          <p>{loaded.error}</p>
          <button type="button" className="button button--small" onClick={loaded.retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : summary ? (
        <SummaryResult summary={summary} made={made} services={services} onShared={() => setVersion((current) => current + 1)} />
      ) : (
        <p role="status">{st('resultLoading')}</p>
      )}
    </div>
  )
}

type SummaryResultProps = { summary: MedicalSummary; made: SummaryFormat | null; services: MedicalSummaryServices; onShared: () => void }

export function SummaryResult({ summary, made, services, onShared }: SummaryResultProps) {
  const { id, number, content } = summary
  // Only when the summary says ready. The clearance looks at the record as it is now, not at the summary.
  const readiness = content.fitness?.readiness
  const canClear = recordRights(useSession().user.permissions).createClearance && (readiness === 'ready-for-onboarding' || readiness === 'ready-with-restrictions')
  const [sharing, setSharing] = useState(made === 'share' && summary.canShare)
  const [busy, setBusy] = useState(made === 'pdf')
  const [message, setMessage] = useState<Message>(null)

  const fetchPdf = useCallback(
    () =>
      services.summaries.pdf(id, number).then(
        ({ blob, fileName }) => {
          saveBlob(blob, fileName)
          setBusy(false)
          setMessage({ kind: 'done', text: ht('actions.done', { name: fileName }) })
        },
        (error: unknown) => {
          setBusy(false)
          setMessage({ kind: 'failed', text: summaryProblem(error) })
        },
      ),
    [services, id, number],
  )
  const download = () => {
    setBusy(true)
    setMessage(null)
    void fetchPdf()
  }

  // The output format chosen in the setup, once.
  const started = useRef(false)
  useEffect(() => {
    if (started.current) return
    started.current = true
    if (made === 'pdf') void fetchPdf()
    if (made === 'print') window.print()
  }, [made, fetchPdf])

  return (
    <div className="summary-result">
      {made ? (
        <div className="print-hidden">
          <SuccessBanner title={st('success')} message={st('successText', { number })} />
        </div>
      ) : null}
      <SummaryReport content={content} />
      <div className="summary-report__cards">
        <KeyValueCard
          title={st('about')}
          rows={[
            { id: 'number', label: st('number'), value: number },
            { id: 'at', label: st('generatedAt'), value: formatMoment(summary.generatedAt) },
            { id: 'by', label: st('generatedBy'), value: summary.generatedByName },
            { id: 'code', label: st('verificationCode'), value: summary.verificationCode },
            ...(summary.notes ? [{ id: 'notes', label: st('notes'), value: summary.notes }] : []),
          ]}
          footer={<p className="hub__muted">{st('snapshot')}</p>}
        />
        {summary.sharedWith ? (
          <Panel title={st('share.shared')} className="print-hidden">
            {summary.sharedWith.length === 0 ? (
              <p className="hub__muted">{st('share.none')}</p>
            ) : (
              <ul className="summary-result__shares">
                {summary.sharedWith.map((share, index) => (
                  <li key={index}>
                    <span>{share.name}</span>
                    <span className="hub__muted">{st('share.sharedAt', { time: formatMoment(share.sharedAt), by: share.sharedByName ?? rt('none') })}</span>
                  </li>
                ))}
              </ul>
            )}
          </Panel>
        ) : null}
      </div>
      <p className="hub__muted">{st('confidential')}</p>
      <div role="status">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>
      <div className="record-wizard__buttons print-hidden">
        <button type="button" className="button" onClick={() => navigate(appPaths.crewRecordInList(content.crew.crewId, content.crew.employeeNumber))}>
          <ArrowLeft size={16} aria-hidden="true" />
          {st('back')}
        </button>
        <button type="button" className="button" onClick={() => window.print()}>
          <Printer size={16} aria-hidden="true" />
          {st('print')}
        </button>
        {summary.canShare ? (
          <button type="button" className="button" onClick={() => setSharing(true)}>
            <Share2 size={16} aria-hidden="true" />
            {st('share.title')}
          </button>
        ) : null}
        {canClear ? (
          <button type="button" className="button" onClick={() => navigate(appPaths.crewClearanceNew(content.crew.crewId))}>
            <FileBadge size={16} aria-hidden="true" />
            {ht('actions.clearance')}
          </button>
        ) : null}
        {summary.canDownload ? (
          <button type="button" className="button button--primary" disabled={busy} aria-busy={busy || undefined} onClick={download}>
            <Download size={16} aria-hidden="true" />
            {st(busy ? 'downloading' : 'download')}
          </button>
        ) : null}
      </div>
      {sharing ? (
        <ShareSummaryDialog
          id={id}
          number={number}
          service={services.summaries}
          onClose={() => setSharing(false)}
          onShared={(count) => {
            setSharing(false)
            setMessage({ kind: 'done', text: st('share.done', { count }) })
            onShared()
          }}
        />
      ) : null}
    </div>
  )
}
