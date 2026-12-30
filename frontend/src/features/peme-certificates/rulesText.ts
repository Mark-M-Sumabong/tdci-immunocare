import { codeText, counted, pt } from './certificateText.ts'
import type { CertificateRequirement, RequirementCondition, ValidityMonths } from './types.ts'

const countries = new Intl.DisplayNames(['en'], { type: 'region' })

/** "PA" → "Panama (PA)"; a code that is no country is shown as sent. */
function countryText(code: string): string {
  if (!/^[A-Z]{2}$/i.test(code)) return code
  const name = countries.of(code.toUpperCase())
  return name && name !== code.toUpperCase() ? `${name} (${code.toUpperCase()})` : code
}

function valueText(input: string, value: string): string {
  return input === 'flagState' ? countryText(value) : input === 'crewAssignment' ? codeText('rules.assignment', value) : value
}

export function neededText({ everyone, conditions }: CertificateRequirement): string {
  return pt(everyone ? 'rules.everyone' : conditions.length > 0 ? 'rules.when' : 'rules.unreadable')
}

/** "Flag state is Panama (PA)". */
export function conditionText({ input, op, values }: RequirementCondition): string {
  return pt(op === 'notIn' ? 'rules.isNot' : 'rules.is', { input: codeText('rules.inputs', input), values: values.map((value) => valueText(input, value)).join(', ') })
}

export const validityText = ({ defaultMonths }: ValidityMonths) => (defaultMonths === null ? pt('rules.notSet') : counted('rules.months', defaultMonths))
export const longestText = ({ maxMonths }: ValidityMonths) => (maxMonths === null ? pt('rules.noLimit') : counted('rules.months', maxMonths))
