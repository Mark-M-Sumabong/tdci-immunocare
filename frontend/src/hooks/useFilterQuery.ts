import { useCallback, useEffect, useState } from 'react'
import { readFilterQuery, writeFilterQuery, type FilterQuery } from '../components/data/filterQuery.ts'

/**
 * A filter bar's values kept in the address (`?category=&from=&to=&q=&page=`), so a filtered view can be bookmarked
 * and shared, and Back returns to it. Changes replace the current entry rather than adding one: filtering isn't a
 * step Back should undo one keystroke at a time. Other query parameters and the hash are kept.
 */
export function useFilterQuery(categories?: readonly string[]): [FilterQuery, (value: FilterQuery) => void] {
  const [value, setValue] = useState<FilterQuery>(() => readFilterQuery(window.location.search, categories))

  useEffect(() => {
    const reread = () => setValue(readFilterQuery(window.location.search, categories))
    window.addEventListener('popstate', reread)
    return () => window.removeEventListener('popstate', reread)
  }, [categories])

  const update = useCallback((next: FilterQuery) => {
    const query = writeFilterQuery(next, window.location.search)
    window.history.replaceState(window.history.state, '', `${window.location.pathname}${query ? `?${query}` : ''}${window.location.hash}`)
    setValue(next)
  }, [])

  return [value, update]
}
