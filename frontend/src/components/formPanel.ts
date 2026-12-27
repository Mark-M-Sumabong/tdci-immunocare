import { createContext } from 'react'

export type FormPanelContextValue = {
  /** The user typed or chose something in the form. Closing it, or finishing, unmounts it. */
  onTouched: () => void
}

/** Set by FormPanelHost: a FormDialog inside it draws itself in place. Null, the default, keeps it a modal dialog. */
export const FormPanelContext = createContext<FormPanelContextValue | null>(null)
