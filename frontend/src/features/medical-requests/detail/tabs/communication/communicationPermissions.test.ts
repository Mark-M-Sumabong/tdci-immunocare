import { describe, expect, it } from 'vitest'
import { Permission } from '../../../../../auth/permissions.ts'
import { communicationPermissions } from './communicationPermissions.ts'

const all = Object.values(Permission)

describe('communicationPermissions', () => {
  it('follow what the viewer holds', () => {
    expect(communicationPermissions(all, false)).toEqual({ canPost: true, canRecord: true, canManageNotes: true, canSendExternal: true, canViewClinical: true })
    expect(communicationPermissions([Permission.MedicalRequestsPostMessage], false)).toEqual({
      canPost: true,
      canRecord: false,
      canManageNotes: false,
      canSendExternal: false,
      canViewClinical: false,
    })
  })

  it('leave only reading to someone who can only read the request', () => {
    expect(communicationPermissions(all, true)).toEqual({ canPost: false, canRecord: false, canManageNotes: false, canSendExternal: false, canViewClinical: true })
  })
})
