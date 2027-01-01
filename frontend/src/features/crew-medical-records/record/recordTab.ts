import { PREVIEW_TABS, type RecordPreviewTab } from '../types.ts'

/** The open section in the address: `?tab=history`. Certificates, the first one, is left out. */
export function readRecordTab(search: string): RecordPreviewTab {
  const wanted = new URLSearchParams(search).get('tab')
  return PREVIEW_TABS.find((tab) => tab === wanted) ?? 'certificates'
}

export const writeRecordTab = (tab: RecordPreviewTab) => (tab === 'certificates' ? '' : `?tab=${tab}`)
