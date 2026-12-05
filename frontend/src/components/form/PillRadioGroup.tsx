import { RadioGroupBase } from './RadioGroupBase.tsx'
import type { RadioGroupProps } from './radioGroup.ts'
import './radioGroups.css'

/**
 * Choose one of a few short options shown as a row of pills (e.g. Priority: Standard / Urgent / Emergency).
 * Keyboard and screen-reader behaviour are those of native radio buttons; see RadioGroupBase.
 */
export function PillRadioGroup<T extends string>(props: RadioGroupProps<T>) {
  return (
    <RadioGroupBase
      {...props}
      variant="pills"
      renderOption={(option) => (
        <>
          {option.icon ? (
            <span className="pill__icon" aria-hidden="true">
              {option.icon}
            </span>
          ) : null}
          {option.label}
        </>
      )}
    />
  )
}
