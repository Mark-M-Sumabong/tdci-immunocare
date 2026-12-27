import { useMemo, type ReactNode } from 'react'
import { FormPanelContext } from './formPanel.ts'

type FormPanelHostProps = {
  onTouched: () => void
  children: ReactNode
}

/**
 * Shows the FormDialog inside it as a part of the page instead of over it (medical-request-tracking.md, decision 7), so
 * a form made for a dialog can also fill a panel. A dialog the form opens on top (Dialog itself) stays modal.
 */
export function FormPanelHost({ onTouched, children }: FormPanelHostProps) {
  const value = useMemo(() => ({ onTouched }), [onTouched])
  return <FormPanelContext value={value}>{children}</FormPanelContext>
}
