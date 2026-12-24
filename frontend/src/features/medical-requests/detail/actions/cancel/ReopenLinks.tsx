import { ArrowRight } from 'lucide-react'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { appPaths, navigate, type RequestOrigin } from '../../../../../routes/appRoute.ts'
import type { RequestDetail, RequestLink } from '../../../types/requestDetail.ts'
import { at } from '../actionText.ts'

/** The copy a cancelled request was reopened as, and the cancelled one a request was copied from; a link when the viewer can open it. */
export function ReopenLinks({ detail, from }: { detail: Pick<RequestDetail, 'reopenedAs' | 'reopenedFrom'>; from: RequestOrigin | null }) {
  const links: { key: 'as' | 'from'; link: RequestLink | undefined }[] = [
    { key: 'as', link: detail.reopenedAs },
    { key: 'from', link: detail.reopenedFrom },
  ]
  return links.map(({ key, link }) =>
    link ? (
      <div key={key} className="pending-change">
        <InfoCallout title={at(`reopen.links.${key}`, { number: link.number })}>
          <p>{at(`reopen.links.${key}Text`)}</p>
          {link.canOpen ? (
            <button type="button" className="button button--small print-hidden" onClick={() => navigate(appPaths.request(link.id, from))}>
              {at('reopen.links.open', { number: link.number })}
              <ArrowRight size={14} aria-hidden="true" />
            </button>
          ) : null}
        </InfoCallout>
      </div>
    ) : null,
  )
}
