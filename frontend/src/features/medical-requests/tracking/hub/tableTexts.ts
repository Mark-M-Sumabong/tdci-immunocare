import type { SelectableTableTexts } from '../../../../components/data/SelectableTable.tsx'
import { ht } from './hubText.ts'

/** The row's button, to return the focus to it when its preview closes. */
export function openButtonId(id: number): string {
  return `hub-request-${id}`
}

export function tableTexts(showing: SelectableTableTexts['showing']): SelectableTableTexts {
  return {
    showing,
    pager: { label: ht('table.pages'), previous: ht('table.previous'), next: ht('table.next'), page: (page) => ht('table.page', { page }) },
    sortBy: ht('table.sortBy'),
    sortOption: (column, direction) => ht(`table.${direction}`, { column }),
    select: ht('table.select'),
    selectPage: ht('table.selectPage'),
  }
}
