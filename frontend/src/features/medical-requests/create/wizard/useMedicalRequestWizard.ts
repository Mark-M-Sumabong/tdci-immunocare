import { useState } from 'react'

export type MedicalRequestWizard = {
  currentIndex: number
  /** The furthest step reached; steps up to it can be revisited from the stepper. */
  reachedIndex: number
  isFirst: boolean
  isLast: boolean
  next: () => void
  back: () => void
  /** Opens a step already reached; later steps are ignored. */
  goTo: (index: number) => void
  /** Marks steps up to `index` as reached (e.g. those a reopened draft has completed). */
  reach: (index: number) => void
  /** Reaches and shows a step (e.g. Step 4 for a reopened draft whose Step 3 is complete). */
  open: (index: number) => void
}

/**
 * Which step of the wizard is shown. It only moves; deciding whether the user may move on (validating and saving
 * the step) is up to the wizard component, which calls next() once that has succeeded.
 */
export function useMedicalRequestWizard(stepCount: number): MedicalRequestWizard {
  const [currentIndex, setCurrentIndex] = useState(0)
  const [reachedIndex, setReachedIndex] = useState(0)
  const lastIndex = Math.max(stepCount - 1, 0)

  return {
    currentIndex,
    reachedIndex,
    isFirst: currentIndex === 0,
    isLast: currentIndex === lastIndex,
    next: () => {
      const target = Math.min(currentIndex + 1, lastIndex)
      setCurrentIndex(target)
      setReachedIndex((reached) => Math.max(reached, target))
    },
    back: () => setCurrentIndex(Math.max(currentIndex - 1, 0)),
    goTo: (index) => {
      if (index >= 0 && index <= reachedIndex) {
        setCurrentIndex(index)
      }
    },
    reach: (index) => setReachedIndex((reached) => Math.max(reached, Math.min(index, lastIndex))),
    open: (index) => {
      const target = Math.max(0, Math.min(index, lastIndex))
      setReachedIndex((reached) => Math.max(reached, target))
      setCurrentIndex(target)
    },
  }
}
