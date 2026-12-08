import { Mail, Phone } from 'lucide-react'
import { mailtoHref, telHref } from './contactHrefs.ts'
import './ContactLinks.css'

type ContactLinksProps = {
  /** Shown as written, e.g. "+63 2 8812 5566". */
  phone?: string | null
  email?: string | null
  /** Accessible names, e.g. "Call WellCare Medical Clinic at +63 2 8812 5566" (translated by the caller). */
  callLabel: (phone: string) => string
  emailLabel: (email: string) => string
  className?: string
}

/**
 * A phone number and an email address as links that open the device's phone or mail app, each with an accessible
 * name that says what it does. A value that can't be dialled or mailed is shown as plain text; nothing is rendered
 * when there is neither.
 */
export function ContactLinks({ phone, email, callLabel, emailLabel, className }: ContactLinksProps) {
  const phoneText = phone?.trim() || null
  const emailText = email?.trim() || null
  if (!phoneText && !emailText) {
    return null
  }

  const tel = phoneText ? telHref(phoneText) : null
  const mailto = emailText ? mailtoHref(emailText) : null
  return (
    <ul className={`contact-links${className ? ` ${className}` : ''}`}>
      {phoneText ? (
        <li>
          <Phone size={14} aria-hidden="true" />
          {tel ? (
            <a href={tel} aria-label={callLabel(phoneText)}>
              {phoneText}
            </a>
          ) : (
            <span>{phoneText}</span>
          )}
        </li>
      ) : null}
      {emailText ? (
        <li>
          <Mail size={14} aria-hidden="true" />
          {mailto ? (
            <a href={mailto} aria-label={emailLabel(emailText)}>
              {emailText}
            </a>
          ) : (
            <span>{emailText}</span>
          )}
        </li>
      ) : null}
    </ul>
  )
}
