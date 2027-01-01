import { useState } from 'react'
import { DataTable, type DataColumn } from '../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { Pager } from '../../../components/navigation/Pager.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { formatDate, formatTime } from '../../../utils/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { codeText, counted, ct } from '../clinicText.ts'
import type { ClinicServices } from '../services/index.ts'
import type { ClinicAppointment, ClinicAppointments, ClinicDetail } from '../types.ts'

const PAGE_SIZE = 10

type AppointmentsTabProps = { detail: ClinicDetail; affected: boolean; service: Pick<ClinicServices, 'appointments'> }

/** The appointments to come that the user may open, those that don't fit first, and how many more there are. */
export function AppointmentsTab({ detail, affected, service }: AppointmentsTabProps) {
  const { id } = detail.clinic
  const [page, setPage] = useState(1)
  const { value, busy, error, retry } = useKept(`${affected} ${page}`, (signal) => service.appointments(id, { affected, page, pageSize: PAGE_SIZE }, signal))
  return (
    <Panel title={ct('appointments.title')}>
      <p className="hub__note">{ct('appointments.text', { zone: detail.timeZoneId })}</p>
      <label className="clinic-check">
        <input
          type="checkbox"
          checked={affected}
          onChange={(event) => {
            setPage(1)
            navigate(appPaths.clinic(id, 'appointments', event.target.checked), { replace: true })
          }}
        />
        {ct('appointments.onlyAffected')}
      </label>
      {error ? (
        <InfoCallout tone="danger" title={ct('appointments.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {ct('retry')}
          </button>
        </InfoCallout>
      ) : !value ? (
        <p role="status">{ct('appointments.loading')}</p>
      ) : (
        <AppointmentList list={value} affected={affected} busy={busy} onPage={setPage} />
      )}
    </Panel>
  )
}

const COLUMNS = (): DataColumn<ClinicAppointment>[] => {
  const column = (id: string) => ({ id, header: ct(`appointments.columns.${id}`) })
  return [
    {
      ...column('request'),
      primary: true,
      cell: ({ requestId, requestNumber }) => (
        <a className="data-table__open" href={appPaths.request(requestId)} onClick={(event) => followLink(event, appPaths.request(requestId))}>
          {requestNumber}
        </a>
      ),
    },
    {
      ...column('crew'),
      cell: ({ name, employeeNumber }) => (
        <span className="hub__stack">
          <span className="hub__strong">{name}</span>
          <span className="hub__muted">{employeeNumber}</span>
        </span>
      ),
    },
    { ...column('when'), cell: ({ date, startTime }) => `${formatDate(date)}, ${formatTime(startTime)}` },
    { ...column('stage'), cell: ({ stage }) => codeText('stage', stage) },
    {
      ...column('problem'),
      cell: ({ problem }) => (problem ? <StatusBadge label={codeText('problem', problem)} tone="danger" /> : <span className="hub__muted">{ct('appointments.fits')}</span>),
    },
  ]
}

/** Exported for the tests. */
export function AppointmentList({ list, affected, busy, onPage }: { list: ClinicAppointments; affected: boolean; busy: boolean; onPage: (page: number) => void }) {
  const { items, total, hidden, page, pageSize } = list
  return (
    <>
      <DataTable
        rows={items}
        columns={COLUMNS()}
        rowKey={({ requestId }) => requestId}
        caption={ct('appointments.title')}
        busy={busy}
        empty={<p>{ct(hidden > 0 ? 'appointments.noneYours' : affected ? 'appointments.noneAffected' : 'appointments.none')}</p>}
      />
      {hidden > 0 ? <p className="hub__note">{counted('appointments.hidden', hidden)}</p> : null}
      <Pager
        page={page}
        hasMore={page * pageSize < total}
        onPage={onPage}
        disabled={busy}
        label={ct('appointments.pages')}
        previousText={ct('table.previous')}
        nextText={ct('table.next')}
        pageText={(number) => ct('table.page', { page: number })}
      />
    </>
  )
}
