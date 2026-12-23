import { t } from '../../i18n/i18n.ts'

/**
 * Shown while a page's code downloads, the first time it is opened (platform-hardening.md, 2.5). Quiet on purpose: on a
 * normal connection it lasts a moment, so it reserves the space and tells screen readers, without a spinner that
 * would only flash.
 */
export function PageLoading() {
  return (
    <div className="page-loading" role="status" aria-live="polite">
      <span className="visually-hidden">{t('app.loading')}</span>
    </div>
  )
}
