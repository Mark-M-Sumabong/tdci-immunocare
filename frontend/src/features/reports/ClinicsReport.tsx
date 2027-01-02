import { useState } from 'react'
import { DataTable } from '../../components/data/DataTable.tsx'
import { SelectField } from '../../components/form/SelectField.tsx'
import { formatCount } from '../../utils/format.ts'
import { CLINIC_SORTS, sortClinics, type ClinicSort } from './reportQuery.ts'
import { TableHeading, type ExportTable } from './ReportSection.tsx'
import { daysText, rt, wholePercentText } from './reportText.ts'
import type { ReportClinics } from './types.ts'

/** The clinics side by side: figures only, without a rank, because they do different examinations. */
export function ClinicsReport({ clinics: { clinics, minimumRequests }, onExport }: { clinics: ReportClinics; onExport?: ExportTable }) {
  const [sort, setSort] = useState<ClinicSort>('completed')
  return (
    <>
      <p className="hub__muted reports__intro">{rt('clinics.intro', { count: minimumRequests })}</p>
      {clinics.length === 0 ? (
        <p className="hub__note">{rt('clinics.empty')}</p>
      ) : (
        <>
          <TableHeading title={rt('clinics.table')} onExport={onExport && (() => onExport('clinics'))} />
          <div className="reports__sort print-hidden">
            <SelectField
              label={rt('clinics.sortBy')}
              value={sort}
              options={CLINIC_SORTS.map((value) => ({ value, label: rt(`clinics.sorts.${value}`) }))}
              onChange={(value) => setSort(value as ClinicSort)}
            />
          </div>
          <DataTable
            className="reports__table"
            caption={rt('clinics.table')}
            rows={sortClinics(clinics, sort, minimumRequests)}
            rowKey={(row) => row.clinicId}
            columns={[
              { id: 'name', header: rt('clinics.clinic'), primary: true, cell: (row) => row.name },
              { id: 'completed', header: rt('counts.completed'), align: 'end', cell: (row) => formatCount(row.completed) },
              { id: 'met', header: rt('performance.met'), align: 'end', cell: (row) => formatCount(row.onTime.met) },
              { id: 'breached', header: rt('performance.breached'), align: 'end', cell: (row) => formatCount(row.onTime.breached) },
              { id: 'percent', header: rt('performance.onTimePercent'), align: 'end', cell: (row) => wholePercentText(row.onTime.onTimePercent) },
              { id: 'clinicDays', header: rt('clinics.clinicDays'), align: 'end', cell: (row) => daysText(row.clinicDays) },
              { id: 'turnaround', header: rt('clinics.turnaround'), align: 'end', cell: (row) => daysText(row.turnaroundDays) },
            ]}
          />
        </>
      )}
    </>
  )
}
