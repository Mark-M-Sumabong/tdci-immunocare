import { Globe, Monitor } from 'lucide-react'
import { describe, expect, it } from 'vitest'
import { CHANNELS, channelLook } from './channelBadges.ts'

describe('channelLook', () => {
  it('has a look for every channel', () => {
    for (const channel of CHANNELS) {
      expect(channelLook(channel).icon).toBeDefined()
    }
    expect(channelLook('WebPortal')).toEqual({ tone: 'info', icon: Monitor })
  })

  it('shows an unknown channel plainly', () => {
    expect(channelLook('Fax')).toEqual({ tone: 'neutral', icon: Globe })
  })
})
