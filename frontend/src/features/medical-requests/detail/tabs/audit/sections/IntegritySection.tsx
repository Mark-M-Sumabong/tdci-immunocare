import { IntegrityStatusCard, type IntegrityStatusTexts } from '../../../../../../components/feedback/IntegrityStatusCard.tsx'
import { auditText, formatAt } from '../auditText.ts'
import { CHECK_RUNNING } from '../services/integrityService.ts'
import type { IntegrityState } from '../useAuditTrail.ts'
import { SectionFailed } from './SectionFailed.tsx'

function texts(): IntegrityStatusTexts {
  return {
    title: auditText('integrity.title'),
    verified: auditText('integrity.verified'),
    checkedAt: (time) => auditText('integrity.checkedAt', { time }),
    newerRecords: (count) => auditText('integrity.newerRecords', { count }),
    notVerified: auditText('integrity.notVerified'),
    failed: (seq, kind) => auditText('integrity.failed', { seq, kind }),
    failureKinds: {
      Changed: auditText('integrity.failureKinds.Changed'),
      Missing: auditText('integrity.failureKinds.Missing'),
      OutOfOrder: auditText('integrity.failureKinds.OutOfOrder'),
    },
    notEnabled: auditText('integrity.notEnabled'),
    verifyNow: auditText('integrity.verifyNow'),
    verifying: auditText('integrity.verifying'),
  }
}

/**
 * System Integrity & Compliance (A4, section 18.5): the stored result of the latest hash-chain check of the client's
 * whole audit trail. It says "verified" only for a stored passing check, and "Verify now" (VerifyAuditIntegrity) runs one.
 */
export function IntegritySection({ integrity, canVerify }: { integrity: IntegrityState; canVerify: boolean }) {
  const { loaded, verified, verifying, verifyError } = integrity
  if (loaded.state.kind !== 'loaded' && loaded.state.kind !== 'loading' && !verified) {
    return <SectionFailed onRetry={loaded.state.kind === 'error' ? loaded.retry : undefined} />
  }
  const data = verified ?? (loaded.state.kind === 'loaded' ? loaded.state.value : null)
  return (
    <IntegrityStatusCard
      data={data}
      texts={texts()}
      formatTime={formatAt}
      canVerify={canVerify && data?.enabled !== false}
      onVerify={integrity.verify}
      verifying={verifying}
      error={
        verifyError === null
          ? undefined
          : verifyError === CHECK_RUNNING
            ? auditText('integrity.running')
            : auditText('integrity.verifyFailed', { message: verifyError })
      }
    />
  )
}
