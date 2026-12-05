import type { CSSProperties } from 'react'
import { CircleCheck } from 'lucide-react'
import { RadioGroupBase } from './RadioGroupBase.tsx'
import type { RadioGroupProps } from './radioGroup.ts'
import './radioGroups.css'

type SelectableCardGroupProps<T extends string> = RadioGroupProps<T> & {
  /** Cards per row on wide screens (default 4); fewer fit on narrow screens. */
  columns?: number
}

/**
 * Choose one of a few options shown as cards with an icon, a title and a short description (e.g. the Request Type
 * cards). Keyboard and screen-reader behaviour are those of native radio buttons; see RadioGroupBase.
 */
export function SelectableCardGroup<T extends string>({ columns = 4, ...props }: SelectableCardGroupProps<T>) {
  return (
    <div className="selectable-cards" style={{ '--selectable-card-columns': columns } as CSSProperties}>
      <RadioGroupBase
        {...props}
        variant="cards"
        renderOption={(option, checked) => (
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
        )}
      />
    </div>
  )
}
