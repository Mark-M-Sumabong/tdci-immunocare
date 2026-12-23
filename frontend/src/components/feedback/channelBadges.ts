import { Building2, Cog, Globe, Monitor, Plug, Smartphone, type LucideIcon } from 'lucide-react'
import type { StatusTone } from './StatusBadge.tsx'

/** The channels an action can come through (medical-request-audit-communication.md, A1.1). */
export const CHANNELS = ['WebPortal', 'System', 'Api', 'ClinicPortal', 'MobileApp'] as const
export type Channel = (typeof CHANNELS)[number]

export type ChannelLook = { tone: StatusTone; icon: LucideIcon }

const LOOKS: Record<Channel, ChannelLook> = {
  WebPortal: { tone: 'info', icon: Monitor },
  System: { tone: 'neutral', icon: Cog },
  Api: { tone: 'neutral', icon: Plug },
  ClinicPortal: { tone: 'success', icon: Building2 },
  MobileApp: { tone: 'info', icon: Smartphone },
}

/** A channel's badge colour and icon; a channel this screen doesn't know yet gets a plain one. */
export function channelLook(channel: string): ChannelLook {
  return (CHANNELS as readonly string[]).includes(channel) ? LOOKS[channel as Channel] : { tone: 'neutral', icon: Globe }
}
