import type { CSSProperties, ReactNode } from 'react'
import { ChoiceGroupBase } from './ChoiceGroupBase.tsx'
import type { RadioOption } from './radioGroup.ts'
import './TimeSlotGrid.css'

/** One time slot. `value` is what onChange receives, e.g. "09:00"; `label` is how it is shown, e.g. "9:00 AM". */
export type TimeSlot<T extends string = string> = {
  value: T
  label: string
  /** The slot can't be chosen (full, or already past). */
  disabled?: boolean
  /** A short visible word under the time, e.g. "Full"; screen readers read it with the time. */
  status?: string
}

type TimeSlotGridProps<T extends string> = {
  /** Groups the radios; also the base of their ids. Must be unique on the page. */
  name: string
  label: string
  slots: readonly TimeSlot<T>[]
  /** The chosen slot's value, or null. */
  value: T | null
  onChange: (value: T) => void
  /** Shown instead of the slots when there are none, e.g. "The clinic is closed on this day." */
  emptyText: string
  /** While the slots load: nothing can be chosen and `loadingText` is shown. */
  loading?: boolean
  loadingText?: string
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  /** Slots per row on wide screens (default 4); fewer fit on narrow screens. */
  columns?: number
  className?: string
}

/**
 * The time slots of a day as a grid of native radio buttons (see ChoiceGroupBase): Tab moves into the group, to the
 * chosen slot, the arrow keys move between the slots that can be chosen, and the group is named by its legend.
 * Slots that are full or past are shown, disabled, with their status. Every visible text comes from the caller.
 */
export function TimeSlotGrid<T extends string>({
  slots,
  value,
  onChange,
  emptyText,
  loading = false,
  loadingText,
  hint,
  disabled,
  columns = 4,
  className,
  ...props
}: TimeSlotGridProps<T>) {
  const options: RadioOption<T>[] = slots.map((slot) => ({
    value: slot.value,
    label: slot.label,
    description: slot.status,
    disabled: slot.disabled,
  }))
  const message = loading ? (loadingText ?? hint) : slots.length === 0 ? emptyText : hint
  const style = { '--time-slot-columns': columns } as CSSProperties

  return (
    <div className={`time-slot-grid${className ? ` ${className}` : ''}`} style={style} aria-busy={loading || undefined}>
      <ChoiceGroupBase
        {...props}
        options={loading ? [] : options}
        hint={message}
        disabled={disabled || loading}
        inputType="radio"
        variant="slots"
        isChecked={(slot) => slot === value}
        onToggle={onChange}
        renderOption={(option) => (
          <>
            <span className="time-slot__time">{option.label}</span>
            {option.description ? <span className="time-slot__status">{option.description}</span> : null}
          </>
        )}
      />
    </div>
  )
}
