import type { ReactNode } from 'react'
import { describedBy, useFieldIds } from './fieldIds.ts'
import { FieldLabel, FieldMessages } from './FieldMessages.tsx'
import type { RadioGroupProps, RadioOption } from './radioGroup.ts'

type RadioGroupBaseProps<T extends string> = RadioGroupProps<T> & {
  variant: 'cards' | 'pills'
  renderOption: (option: RadioOption<T>, checked: boolean) => ReactNode
}

/**
 * A radio group on native radio buttons, so the browser provides the keyboard behaviour screen-reader users expect:
 * Tab moves into the group (to the chosen option), the arrow keys move between options and choose them, Space chooses.
 * The group is a fieldset with role="radiogroup", named by its legend; the error and hint are attached to every radio
 * with aria-describedby, so they are read when the group is entered.
 */
export function RadioGroupBase<T extends string>({
  name,
  label,
  options,
  value,
  onChange,
  required,
  requiredText,
  hint,
  error,
  disabled,
  hideLabel,
  className,
  variant,
  renderOption,
}: RadioGroupBaseProps<T>) {
  const ids = useFieldIds(name)
  const describedby = describedBy(ids, hint, error)

  return (
    <fieldset
      className={`field radio-group radio-group--${variant}${className ? ` ${className}` : ''}`}
      role="radiogroup"
      aria-labelledby={ids.label}
      aria-required={required || undefined}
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
          const checked = option.value === value
          const optionId = `${ids.control}-${option.value}`
          return (
            <label
              key={option.value}
              htmlFor={optionId}
              className={`radio-group__option${checked ? ' radio-group__option--checked' : ''}${option.disabled ? ' radio-group__option--disabled' : ''}`}
            >
              <input
                id={optionId}
                type="radio"
                className="visually-hidden"
                name={name}
                value={option.value}
                checked={checked}
                disabled={option.disabled}
                aria-describedby={describedby}
                onChange={() => onChange(option.value)}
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
