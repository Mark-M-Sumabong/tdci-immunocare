/**
 * Money as the API sends it (medical-request-detail.md, section 17.1): an exact decimal string with two decimals and a
 * currency code, e.g. { amount: '8200.00', currency: 'PHP' }. Every amount, split and total is worked out on the
 * server; the browser only formats. Nothing here turns an amount into a number: the digits are grouped as text, and
 * Intl is asked only for the currency's symbol and where it goes.
 */
export type Money = { amount: string; currency: string }

const AMOUNT = /^(-?)(\d+)\.(\d{2})$/
const PERCENT = /^(\d{1,3})\.(\d)$/

type Template = { positive: Intl.NumberFormatPart[]; negative: Intl.NumberFormatPart[] }

const templates = new Map<string, Template | null>()

/** The en-PH layout of an amount in this currency (symbol, sign and separators), or null for an unknown code. */
function templateFor(currency: string): Template | null {
  if (!templates.has(currency)) {
    try {
      const format = new Intl.NumberFormat('en-PH', { style: 'currency', currency, minimumFractionDigits: 2, maximumFractionDigits: 2 })
      // Sample values only, for the layout: the real digits replace theirs below.
      templates.set(currency, { positive: format.formatToParts(1), negative: format.formatToParts(-1) })
    } catch {
      templates.set(currency, null)
    }
  }

  return templates.get(currency) ?? null
}

/** "1234567" → "1,234,567" (en-PH groups by three). */
function groupDigits(digits: string): string {
  const trimmed = digits.replace(/^0+(?=\d)/, '')
  return trimmed.replace(/\B(?=(\d{3})+(?!\d))/g, ',')
}

/**
 * An amount for the screen in the en-PH style: { amount: '8200.00', currency: 'PHP' } → "₱8,200.00". The digits are
 * the server's, unchanged. Text the API should never send (a malformed amount, an unknown currency) is shown as it
 * came, with its code, rather than guessed at.
 */
export function formatMoney({ amount, currency }: Money): string {
  const match = AMOUNT.exec(amount)
  const template = templateFor(currency)
  if (!match || !template) {
    return `${currency} ${amount}`
  }

  const [, sign, whole, fraction] = match
  const parts = sign === '-' && /[1-9]/.test(whole + fraction) ? template.negative : template.positive
  let wroteWhole = false
  return parts
    .map((part) => {
      switch (part.type) {
        case 'integer':
          // One integer part for small samples; written once, with all the digits.
          if (wroteWhole) {
            return ''
          }
          wroteWhole = true
          return groupDigits(whole)
        case 'group':
          return ''
        case 'fraction':
          return fraction
        default:
          return part.value
      }
    })
    .join('')
}

/** A percentage as the API sends it, one decimal: "83.3" → "83.3%". Anything else is shown as it came. */
export function formatPercentText(percent: string): string {
  return PERCENT.test(percent) ? `${percent}%` : percent
}

/** "83.3" → 833 (tenths of a percent), read from the text; null when it isn't one. For drawing only, never shown. */
export function percentTenths(percent: string): number | null {
  const match = PERCENT.exec(percent)
  if (!match) {
    return null
  }
  const tenths = Number.parseInt(match[1], 10) * 10 + Number.parseInt(match[2], 10)
  return tenths <= 1000 ? tenths : null
}
