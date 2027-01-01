import { addDays } from '../../../components/calendar/calendarDates.ts'
import { ct } from '../clinicText.ts'
import type { ClinicContract, ClinicPriceItem, ClinicPriceVersion, PriceKind } from '../types.ts'
import type { ChangeFields } from './useClinicChange.ts'

// Prices and contracts: what is shown of them, and what their dialogs send. Pure. Every rule is the server's.

export type PriceAction = 'change' | 'end' | 'withdraw' | 'again'

export type PriceState = {
  current: ClinicPriceVersion | null
  /** The one that waits; at most one does. */
  upcoming: ClinicPriceVersion | null
  /** Newest first. */
  earlier: ClinicPriceVersion[]
  /** What can be done now. While a change waits, it has to be withdrawn first. */
  actions: PriceAction[]
}

export function priceState({ versions }: ClinicPriceItem): PriceState {
  const one = (status: ClinicPriceVersion['status']) => versions.find((version) => version.status === status) ?? null
  const [current, upcoming] = [one('current'), one('upcoming')]
  return {
    current,
    upcoming,
    earlier: versions.filter((version) => version.status === 'past'),
    actions: upcoming ? ['withdraw'] : current ? ['change', 'end'] : ['again'],
  }
}

/** As the API takes it: "1,250.5" is sent as "1250.5". Anything else goes as typed, for the server to refuse. */
export function priceText(typed: string): string {
  const text = typed.trim()
  return /^\d{1,3}(,\d{3})+(\.\d*)?$/.test(text) ? text.replaceAll(',', '') : text
}

export const PRICE_FIELDS = ['itemCode', 'itemName', 'kind', 'packageId', 'inclusionIds', 'price', 'from'] as const
export type PriceForm = { code: string; name: string; kind: PriceKind | null; packageId: string; inclusionIds: number[]; price: string; from: string }

export const missingPrice = ({ code, name, kind, packageId, inclusionIds, price, from }: PriceForm): ChangeFields => ({
  ...(packageId ? {} : { packageId: ct('prices.choosePackage') }),
  ...(kind ? {} : { kind: ct('prices.chooseKind') }),
  ...(packageId && kind && inclusionIds.length === 0 ? { inclusionIds: ct('prices.chooseInclusions') } : {}),
  ...(code.trim() ? {} : { itemCode: ct('prices.enterCode') }),
  ...(name.trim() ? {} : { itemName: ct('prices.enterName') }),
  ...missingVersion({ price, from }),
})

export const missingVersion = ({ price, from }: { price: string; from: string }): ChangeFields => ({
  ...(price.trim() ? {} : { price: ct('prices.enterPrice') }),
  ...(from ? {} : { from: ct('prices.chooseDate') }),
})

export const priceInput = ({ code, name, kind, packageId, inclusionIds, price, from }: PriceForm) => ({
  itemCode: code.trim(),
  itemName: name.trim(),
  kind,
  packageId: Number(packageId),
  inclusionIds,
  price: priceText(price),
  from,
})

export type ContractForm = { reference: string; startsOn: string; endsOn: string; notes: string }
export const CONTRACT_FIELDS = ['reference', 'startsOn', 'endsOn', 'notes'] as const

/** A renewal starts the day after the last contract, so there is no gap. */
export function nextContract(contracts: readonly ClinicContract[], today: string): ContractForm {
  const last = contracts
    .filter((contract) => contract.status !== 'called-off')
    .map((contract) => contract.endedOn ?? contract.endsOn)
    .sort()
    .at(-1)
  return { reference: '', startsOn: last && last >= today ? addDays(last, 1) : today, endsOn: '', notes: '' }
}

export const missingContract = ({ reference, startsOn, endsOn }: ContractForm): ChangeFields => ({
  ...(reference.trim() ? {} : { reference: ct('contracts.enterReference') }),
  ...(startsOn ? {} : { startsOn: ct('prices.chooseDate') }),
  ...(endsOn ? {} : { endsOn: ct('prices.chooseDate') }),
})

export const contractInput = ({ reference, startsOn, endsOn, notes }: ContractForm) => ({ reference: reference.trim(), startsOn, endsOn, notes: notes.trim() || null })

/** One that is over, ended already or in its last day can't be ended early. */
export const canEnd = ({ status, endedOn, endsOn }: ClinicContract, today: string) =>
  endedOn === null && (status === 'upcoming' || (status === 'current' && today < endsOn))
