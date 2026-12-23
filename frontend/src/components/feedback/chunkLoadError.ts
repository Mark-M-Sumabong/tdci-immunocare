/**
 * Whether an error is a page's code failing to download: usually because a new version was deployed and the old file
 * names are gone, sometimes a dropped connection. Trying again in place can't help; reloading the page does
 * (platform-hardening.md, 2.5). The messages are the browsers' own, and Vite's for a page's styles.
 */
export function isChunkLoadError(error: unknown): boolean {
  const message = error instanceof Error ? error.message : typeof error === 'string' ? error : ''
  return /failed to fetch dynamically imported module|error loading dynamically imported module|importing a module script failed|unable to preload css/i.test(
    message,
  )
}
