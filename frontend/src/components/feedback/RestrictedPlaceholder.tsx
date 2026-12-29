import { Lock } from 'lucide-react'
import './RestrictedPlaceholder.css'

/** Stands where details the viewer may not read would be. The server leaves them out; this only says so. */
export function RestrictedPlaceholder({ title, text }: { title: string; text: string }) {
  return (
    <div className="restricted-placeholder" role="note">
      <Lock size={20} aria-hidden="true" />
      <p className="restricted-placeholder__title">{title}</p>
      <p>{text}</p>
    </div>
  )
}
