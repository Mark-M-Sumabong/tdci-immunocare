import { useLoad } from '../useRequestDetail.ts'
import { VersionHistorySection } from '../tabs/audit/sections/VersionHistorySection.tsx'
import { apiVersionsService, type VersionsService } from '../tabs/audit/services/versionsService.ts'
import type { VersionsData } from '../tabs/audit/types.ts'
import '../tabs/audit/AuditTrailTab.css'
import { at } from './actionText.ts'

type ChangeLogCardProps = {
  requestId: number
  /** The request's version: another one loads the log again. */
  version: number
  service?: VersionsService
}

/** Change Log (Request Updates): the request's versions, as on the Audit Trail tab and only for whoever gets that tab. */
export function ChangeLogCard({ requestId, version, service = apiVersionsService }: ChangeLogCardProps) {
  const versions = useLoad<VersionsData>(`change-log:${requestId}:${version}`, true, (signal) => service.list(requestId, signal))
  return <VersionHistorySection versions={versions} title={at('changeLog.title')} />
}
