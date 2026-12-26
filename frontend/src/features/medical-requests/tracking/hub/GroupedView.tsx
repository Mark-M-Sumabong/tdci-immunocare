import type { ReactNode } from 'react'
import type { DataColumn } from '../../../../components/data/DataTable.tsx'
import { SelectableTable } from '../../../../components/data/SelectableTable.tsx'
import { formatCount } from '../../../../utils/format.ts'
import type { TrackingGroup, TrackingList } from '../types.ts'
import { counted, ht } from './hubText.ts'
import { CrewCell } from './requestCells.tsx'
import { tableTexts } from './tableTexts.ts'

type GroupedViewProps = {
  list: TrackingList
  by: 'crew' | 'clinic'
  busy: boolean
  onPage: (page: number) => void
  /** Opens a group: the table, filtered to it. */
  onOpen: (group: TrackingGroup) => void
  empty: ReactNode
}

/** By Crew and By Clinic: a line for each crew member or clinic, by name, with the filters' counts. */
export function GroupedView({ list, by, busy, onPage, onOpen, empty }: GroupedViewProps) {
  const figure = (id: 'total' | 'inProgress' | 'completed' | 'withIssues'): DataColumn<TrackingGroup> => ({
    id,
    header: ht(`groups.${id}`),
    align: 'end',
    cell: (group) => formatCount(group[id]),
  })
  return (
    <>
      <SelectableTable
        rows={list.groups ?? []}
        columns={[
          {
            id: 'name',
            header: ht(`groups.${by}`),
            primary: true,
            cell: (group) => (
              <button
                type="button"
                className="data-table__open"
                aria-label={ht(by === 'crew' ? 'groups.openCrew' : 'groups.openClinic', { name: group.name })}
                onClick={() => onOpen(group)}
              >
                {by === 'crew' ? <CrewCell name={group.name} code={group.code} /> : group.name}
              </button>
            ),
          },
          figure('total'),
          figure('inProgress'),
          figure('completed'),
          figure('withIssues'),
        ]}
        rowKey={(group) => group.key}
        caption={ht(`groups.${by}Caption`)}
        sort=""
        onSort={() => undefined}
        page={list.page}
        pageSize={list.pageSize}
        total={list.total}
        onPage={onPage}
        texts={tableTexts((from, to, total) => counted(by === 'crew' ? 'groups.showingCrew' : 'groups.showingClinic', total, { from, to }))}
        empty={empty}
        busy={busy}
      />
      {by === 'clinic' ? <p className="hub__muted hub__note">{ht('groups.clinicNote')}</p> : null}
    </>
  )
}
