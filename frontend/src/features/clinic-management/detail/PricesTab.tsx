import { useState } from 'react'
import { DataTable, type DataColumn } from '../../../components/data/DataTable.tsx'
import { MoneyText } from '../../../components/data/MoneyText.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatDate } from '../../../utils/format.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { codeText, counted, ct } from '../clinicText.ts'
import type { ClinicPriceItem, ClinicPrices, ClinicPriceVersion, PeriodStatus } from '../types.ts'
import { CardAction, type ClinicTabProps } from './clinicTab.tsx'
import { AddPriceDialog, ChangePriceDialog, EndPriceDialog, WithdrawPriceDialog } from './PriceDialogs.tsx'
import { priceState, type PriceAction } from './priceForms.ts'

const PERIOD_TONES: Record<PeriodStatus, StatusTone> = { current: 'success', upcoming: 'info', past: 'neutral' }

type Editing = 'add' | { item: ClinicPriceItem; action: PriceAction }

/** What the clinic charges now, next and before. Only for viewers who may see costs; the server leaves it out for others. */
export function PricesTab({ detail, canManage, busy, service, onSaved, onOutdated }: ClinicTabProps) {
  const { id } = detail.clinic
  const [editing, setEditing] = useState<Editing | null>(null)
  const { value, error, busy: loading, retry } = useKept(`prices ${detail.version}`, (signal) => service.prices(id, signal))
  const close = () => setEditing(null)
  const dialog = {
    detail,
    service,
    onOutdated,
    onClose: close,
    onSaved: (message: string) => {
      close()
      onSaved(message)
    },
  }
  return (
    <Panel
      title={ct('prices.title')}
      action={canManage ? <CardAction label={ct('prices.add')} text={ct('prices.add')} disabled={busy || !value} onClick={() => setEditing('add')} /> : undefined}
    >
      <p className="hub__note clinic__intro">{ct('prices.text')}</p>
      {error ? (
        <InfoCallout tone="danger" title={ct('prices.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {ct('retry')}
          </button>
        </InfoCallout>
      ) : !value ? (
        <p role="status">{ct('prices.loading')}</p>
      ) : (
        <PriceList prices={value} busy={busy || loading} onAction={canManage ? (item, action) => setEditing({ item, action }) : undefined} />
      )}
      {editing === 'add' && value ? (
        <AddPriceDialog {...dialog} packages={value.packages} />
      ) : editing && editing !== 'add' ? (
        editing.action === 'withdraw' ? (
          <WithdrawPriceDialog {...dialog} item={editing.item} />
        ) : editing.action === 'end' ? (
          <EndPriceDialog {...dialog} item={editing.item} />
        ) : (
          <ChangePriceDialog {...dialog} item={editing.item} />
        )
      ) : null}
    </Panel>
  )
}

/** "From Jan 1, 2027", with the last day when there is one. */
const periodText = ({ from, lastDay }: ClinicPriceVersion) =>
  lastDay ? ct('prices.fromTo', { from: formatDate(from), to: formatDate(lastDay) }) : ct('prices.since', { from: formatDate(from) })

function Priced({ version }: { version: ClinicPriceVersion }) {
  return (
    <span className="hub__stack">
      <MoneyText money={{ amount: version.price, currency: version.currency }} />
      <span className="hub__muted">{periodText(version)}</span>
    </span>
  )
}

/** Without `onAction` the list is only read. */
export function PriceList({ prices, busy, onAction }: { prices: ClinicPrices; busy: boolean; onAction?: (item: ClinicPriceItem, action: PriceAction) => void }) {
  const none = <span className="hub__muted">{ct('none')}</span>
  const column = (id: string) => ({ id, header: ct(`prices.columns.${id}`) })
  const columns: DataColumn<ClinicPriceItem>[] = [
    {
      ...column('item'),
      primary: true,
      cell: ({ name, code }) => (
        <span className="hub__stack">
          <span className="hub__strong">{name}</span>
          <span className="hub__muted">{code}</span>
        </span>
      ),
    },
    {
      ...column('package'),
      cell: ({ package: { name }, kind, covers }) => (
        <span className="hub__stack">
          <span>{name}</span>
          <span className="hub__muted">{ct('prices.kindCovers', { kind: codeText('prices.kind', kind), covers: covers.map((one) => one.name).join(', ') })}</span>
        </span>
      ),
    },
    {
      ...column('current'),
      cell: (item) => {
        const { current, earlier } = priceState(item)
        return (
          <span className="hub__stack">
            {current ? <Priced version={current} /> : none}
            {earlier.length > 0 ? (
              <details className="clinic__earlier">
                <summary>{counted('prices.earlier', earlier.length)}</summary>
                {earlier.map((version) => (
                  <Priced key={version.id} version={version} />
                ))}
              </details>
            ) : null}
          </span>
        )
      },
    },
    {
      ...column('next'),
      cell: (item) => {
        const { upcoming } = priceState(item)
        return upcoming ? <Priced version={upcoming} /> : none
      },
    },
    { ...column('status'), cell: ({ status }) => <StatusBadge label={codeText('prices.status', status)} tone={PERIOD_TONES[status] ?? 'neutral'} /> },
    ...(onAction
      ? [
          {
            ...column('actions'),
            cell: (item: ClinicPriceItem) => (
              <span className="clinic__row-actions">
                {priceState(item).actions.map((action) => (
                  <CardAction key={action} text={ct(`prices.${action}`)} label={ct('prices.actionFor', { action: ct(`prices.${action}`), name: item.name })} disabled={busy} onClick={() => onAction(item, action)} />
                ))}
              </span>
            ),
          },
        ]
      : []),
  ]
  return (
    <>
      {prices.unpricedPackages.length > 0 ? (
        <InfoCallout tone="warning" title={ct('prices.unpriced')}>
          <p>{prices.unpricedPackages.map(({ name }) => name).join(', ')}</p>
        </InfoCallout>
      ) : null}
      <DataTable rows={prices.items} columns={columns} rowKey={({ code }) => code} caption={ct('prices.title')} busy={busy} empty={<p>{ct('prices.none')}</p>} />
    </>
  )
}
