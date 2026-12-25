import type { MouseEvent } from 'react'
import { navigate } from '../../../routes/appRoute.ts'

/** Opens a link in the app for a plain click; Ctrl/Cmd-click and middle-click still open a new browser tab. */
export function followLink(event: MouseEvent<HTMLAnchorElement>, href: string): void {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
    return
  }
  event.preventDefault()
  navigate(href)
}
