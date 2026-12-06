import type { ReactNode } from 'react'
import { ChoiceGroupBase } from './ChoiceGroupBase.tsx'
import type { RadioGroupProps, RadioOption } from './radioGroup.ts'

type RadioGroupBaseProps<T extends string> = RadioGroupProps<T> & {
  variant: 'cards' | 'pills'
  renderOption: (option: RadioOption<T>, checked: boolean) => ReactNode
}

/**
 * A radio group on native radio buttons (see ChoiceGroupBase for the keyboard and screen-reader behaviour): a
 * fieldset with role="radiogroup", named by its legend.
 */
export function RadioGroupBase<T extends string>({ value, onChange, ...props }: RadioGroupBaseProps<T>) {
  return <ChoiceGroupBase {...props} inputType="radio" isChecked={(option) => option === value} onToggle={onChange} />
}
