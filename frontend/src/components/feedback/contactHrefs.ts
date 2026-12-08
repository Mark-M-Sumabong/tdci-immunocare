/** The phone number as a `tel:` address: its digits, with a leading + kept. Null when nothing is left to dial. */
export function telHref(phone: string): string | null {
  const trimmed = phone.trim()
  const digits = trimmed.replace(/\D/g, '')
  return digits ? `tel:${trimmed.startsWith('+') ? '+' : ''}${digits}` : null
}

/**
 * A `mailto:` address, only for something shaped like one email address: no spaces, `?` or `#`, so nothing can add
 * a subject, body or other recipients.
 */
export function mailtoHref(email: string): string | null {
  const trimmed = email.trim()
  return /^[^\s@?#,;]+@[^\s@?#,;]+\.[^\s@?#,;]+$/.test(trimmed) ? `mailto:${trimmed}` : null
}
