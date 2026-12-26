import { Zap } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { formatCount } from '../../../../../utils/format.ts'
import type { Kept } from '../../hub/useKept.ts'
import type { QuickTrack } from '../../types.ts'
import { countedText, ft } from '../flowText.ts'
import { QUICK_TRACK_PRESETS, writeSearch, type QuickTrackPreset } from './searchQuery.ts'

type QuickTrackCardProps = {
  quickTrack: Kept<QuickTrack>
  /** The preset whose list is shown. */
  active: QuickTrackPreset | null
  onOpen: (preset: QuickTrackPreset) => void
}

/** The preset lists with their counts. Those the user may not see aren't sent. Each is an address of step 1. */
export function QuickTrackCard({ quickTrack, active, onOpen }: QuickTrackCardProps) {
  const counts = new Map(quickTrack.value?.presets.map((preset) => [preset.key, preset.count]))
  return (
    <Panel title={ft('quickTrack.title')} icon={<Zap size={18} aria-hidden="true" />}>
      {quickTrack.error ? (
        <div className="track__stack">
          <p className="hub__problem">{ft('quickTrack.loadFailed')}</p>
          <button type="button" className="button button--small" onClick={quickTrack.retry}>
            {ft('quickTrack.retry')}
          </button>
        </div>
      ) : quickTrack.value === null ? (
        <p role="status">{ft('quickTrack.loading')}</p>
      ) : (
        <ul className="track__presets" aria-label={ft('quickTrack.label')}>
          {QUICK_TRACK_PRESETS.filter((preset) => counts.has(preset)).map((preset) => {
            const count = counts.get(preset) ?? 0
            return (
              <li key={preset}>
                <a
                  className={`track__preset${preset === active ? ' track__preset--active' : ''}`}
                  href={`${appPaths.track}?${writeSearch({ kind: 'preset', preset, page: 1 })}`}
                  aria-current={preset === active ? 'true' : undefined}
                  onClick={(event) => {
                    // The same page: only its list changes. Ctrl/Cmd-click still opens a new browser tab.
                    if (event.button === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey) {
                      event.preventDefault()
                      onOpen(preset)
                    }
                  }}
                >
                  <span className="hub__stack">
                    <span className="hub__strong">{ft(`quickTrack.presets.${preset}`)}</span>
                    <span className="hub__muted">{ft(`quickTrack.hints.${preset}`)}</span>
                  </span>
                  <span className="track__count" aria-hidden="true">
                    {formatCount(count)}
                  </span>
                  <span className="visually-hidden">{countedText('quickTrack.count', count)}</span>
                </a>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}
