import type { ReactNode } from 'react'
import { describedBy, useFieldIds } from './fieldIds.ts'
import { FieldLabel, FieldMessages } from './FieldMessages.tsx'
import type { ChoiceGroupCommonProps, RadioOption } from './radioGroup.ts'

type ChoiceGroupBaseProps<T extends string> = ChoiceGroupCommonProps<T> & {
  /** radio: choose one (role="radiogroup"); checkbox: choose any number (a plain group of checkboxes). */
  inputType: 'radio' | 'checkbox'
  variant: 'cards' | 'pills' | 'slots'
  isChecked: (value: T) => boolean
  onToggle: (value: T) => void
  renderOption: (option: RadioOption<T>, checked: boolean) => ReactNode
}

/**
 * A group of native radio buttons or checkboxes, so the browser provides the keyboard behaviour screen-reader users
 * expect. Radios: Tab moves into the group (to the chosen option), the arrow keys move between options and choose
 * them. Checkboxes: Tab moves from one to the next, Space checks or unchecks. The group is a fieldset named by its
 * legend; the error and hint are attached to every input with aria-describedby, so they are read when it is focused.
 */
export function ChoiceGroupBase<T extends string>({
  name,
  label,
  options,
  required,
  requiredText,
  hint,
  error,
  disabled,
  hideLabel,
  className,
  inputType,
  variant,
  isChecked,
  onToggle,
  renderOption,
}: ChoiceGroupBaseProps<T>) {
  const ids = useFieldIds(name)
  const describedby = describedBy(ids, hint, error)
  const radio = inputType === 'radio'

  return (
    <fieldset
      className={`field radio-group radio-group--${variant}${radio ? '' : ' radio-group--multiple'}${className ? ` ${className}` : ''}`}
      // A fieldset is already a group; radios additionally get the radiogroup role, which supports aria-required.
      role={radio ? 'radiogroup' : undefined}
      aria-labelledby={ids.label}
      aria-required={(radio && required) || undefined}
      aria-invalid={error ? true : undefined}
      disabled={disabled}
    >
      <legend className={hideLabel ? 'visually-hidden' : 'radio-group__legend'}>
        <FieldLabel ids={ids} required={required} requiredText={requiredText} asText>
          {label}
        </FieldLabel>
      </legend>
      <div className="radio-group__options">
        {options.map((option) => {
          const checked = isChecked(option.value)
          const optionId = `${ids.control}-${option.value}`
          return (
            <label
              key={option.value}
              htmlFor={optionId}
              className={`radio-group__option${checked ? ' radio-group__option--checked' : ''}${option.disabled ? ' radio-group__option--disabled' : ''}`}
            >
              <input
                id={optionId}
                type={inputType}
                className="visually-hidden"
                name={name}
                value={option.value}
                checked={checked}
                disabled={option.disabled}
                aria-describedby={describedby}
                onChange={() => onToggle(option.value)}
              />
              {renderOption(option, checked)}
            </label>
          )
        })}
      </div>
      <FieldMessages ids={ids} hint={hint} error={error} />
    </fieldset>
  )
}
