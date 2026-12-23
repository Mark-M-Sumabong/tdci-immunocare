import { StatusBadge } from './StatusBadge.tsx'
import { channelLook } from './channelBadges.ts'
import './ChannelBadge.css'

type ChannelBadgeProps = {
  /** The API's channel, e.g. `WebPortal`; it picks the colour and icon. */
  channel: string
  /** The channel as text (translated), e.g. "Web Portal". */
  label: string
  /** A line under the badge (translated), e.g. "Recorded on behalf of Dr. Reyes via Email". */
  detail?: string
  /** Read before the label by screen readers, e.g. "Channel:". */
  prefix?: string
  className?: string
}

/** Where an action came from: a status badge with the channel's icon, and an optional note under it. */
export function ChannelBadge({ channel, label, detail, prefix, className }: ChannelBadgeProps) {
  const { tone, icon: Icon } = channelLook(channel)
  const badge = <StatusBadge label={label} tone={tone} prefix={prefix} icon={<Icon size={12} />} />
  if (!detail) {
    return className ? <span className={className}>{badge}</span> : badge
  }
  return (
    <span className={`channel-badge${className ? ` ${className}` : ''}`}>
      {badge}
      <span className="channel-badge__detail">{detail}</span>
    </span>
  )
}
