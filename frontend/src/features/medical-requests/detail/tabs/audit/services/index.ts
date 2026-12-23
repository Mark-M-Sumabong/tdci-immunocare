import { apiAccessLogService, type AccessLogService } from './accessLogService.ts'
import { apiAuditTrailService, type AuditTrailService } from './auditTrailService.ts'
import { apiIntegrityService, type IntegrityService } from './integrityService.ts'
import { apiVersionsService, type VersionsService } from './versionsService.ts'

/** Everything the Audit Trail tab loads, so a test or a demo can swap the API for mocks in one place. */
export type AuditServices = {
  auditTrail: AuditTrailService
  versions: VersionsService
  accessLog: AccessLogService
  integrity: IntegrityService
}

export const apiAuditServices: AuditServices = {
  auditTrail: apiAuditTrailService,
  versions: apiVersionsService,
  accessLog: apiAccessLogService,
  integrity: apiIntegrityService,
}
