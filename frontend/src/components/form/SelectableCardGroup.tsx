import type { CSSProperties } from 'react'
import { CircleCheck } from 'lucide-react'
import { ChoiceGroupBase } from './ChoiceGroupBase.tsx'
import type { CheckboxGroupProps, RadioGroupProps, RadioOption } from './radioGroup.ts'
import './radioGroups.css'

type CardLayout = {
  /** Cards per row on wide screens (default 4); fewer fit on narrow screens. */
  columns?: number
}

/** One card is chosen (radio semantics): the default. */
type SingleSelectProps<T extends string> = RadioGroupProps<T> & CardLayout & { multiple?: false }

/** Any number of cards are chosen (checkbox semantics). */
type MultiSelectProps<T extends string> = CheckboxGroupProps<T> & CardLayout & { multiple: true }

type SelectableCardGroupProps<T extends string> = SingleSelectProps<T> | MultiSelectProps<T>

function renderCard<T extends string>(option: RadioOption<T>, checked: boolean) {
  return (
    <>
      {option.icon ? (
        <span className="selectable-card__icon" aria-hidden="true">
          {option.icon}
        </span>
      ) : null}
      <span className="selectable-card__text">
        <span className="selectable-card__title">{option.label}</span>
        {option.description ? <span className="selectable-card__description">{option.description}</span> : null}
      </span>
      {checked ? <CircleCheck className="selectable-card__check" size={18} aria-hidden="true" /> : null}
    </>
  )
}

/**
 * Options shown as cards with an icon, a title and a short description. By default one card is chosen (e.g. the
 * Request Type cards), with the behaviour of native radio buttons. With `multiple`, any number are chosen (e.g. the
 * medical services), with the behaviour of native checkboxes: Tab to each card, Space to check or uncheck it.
 */
export function SelectableCardGroup<T extends string>(props: SelectableCardGroupProps<T>) {
  const style = { '--selectable-card-columns': props.columns ?? 4 } as CSSProperties

  if (props.multiple) {
    const { value, onChange, ...rest } = props
    const toggle = (option: T) => {
      const next = value.includes(option) ? value.filter((v) => v !== option) : [...value, option]
      // Keep the order of the options, whatever order the cards were clicked in.
      onChange(props.options.map((o) => o.value).filter((v) => next.includes(v)))
    }
    return (
      <div className="selectable-cards" style={style}>
        <ChoiceGroupBase
          {...rest}
          inputType="checkbox"
          variant="cards"
          isChecked={(option) => value.includes(option)}
          onToggle={toggle}
          renderOption={renderCard}
        />
      </div>
    )
  }

  // columns and multiple pass through too; ChoiceGroupBase reads only the props it names.
  const { value, onChange, ...rest } = props
  return (
    <div className="selectable-cards" style={style}>
      <ChoiceGroupBase
        {...rest}
        inputType="radio"
        variant="cards"
        isChecked={(option) => option === value}
        onToggle={onChange}
        renderOption={renderCard}
      />
    </div>
  )
}
