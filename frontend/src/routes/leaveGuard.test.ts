import { afterEach, describe, expect, it, vi } from 'vitest'
import { hasLeaveGuard, requestLeave, setLeaveGuard } from './leaveGuard.ts'

let release: () => void = () => {}
afterEach(() => release())

describe('requestLeave', () => {
  it('leaves at once when no page asks', () => {
    const leave = vi.fn()
    requestLeave(leave)
    expect(leave).toHaveBeenCalledOnce()
  })

  it('stays until the guard lets go, then no longer asks', () => {
    let agree: () => void = () => {}
    release = setLeaveGuard((go) => {
      agree = go
    })
    const leave = vi.fn(() => expect(hasLeaveGuard()).toBe(false))
    requestLeave(leave)
    expect(leave).not.toHaveBeenCalled()
    expect(hasLeaveGuard()).toBe(true)
    agree()
    expect(leave).toHaveBeenCalledOnce()
  })

  it("does not remove another page's guard", () => {
    const releaseFirst = setLeaveGuard(() => {})
    release = setLeaveGuard(() => {})
    releaseFirst()
    expect(hasLeaveGuard()).toBe(true)
    release()
    expect(hasLeaveGuard()).toBe(false)
  })
})
