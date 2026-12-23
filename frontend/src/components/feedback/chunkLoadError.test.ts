import { describe, expect, it } from 'vitest'
import { isChunkLoadError } from './chunkLoadError.ts'

describe('isChunkLoadError', () => {
  it.each([
    ['Chrome and Edge', 'Failed to fetch dynamically imported module: https://immunocare.example.com/assets/AuditPage-x1.js'],
    ['Firefox', 'error loading dynamically imported module: https://immunocare.example.com/assets/AuditPage-x1.js'],
    ['Safari', 'Importing a module script failed.'],
    ['Vite, for a page’s styles', 'Unable to preload CSS for /assets/AuditPage-x1.css'],
  ])('recognises %s', (_, message) => {
    expect(isChunkLoadError(new TypeError(message))).toBe(true)
  })

  it.each([
    ['a rendering bug', new TypeError("Cannot read properties of undefined (reading 'name')")],
    ['an API failure', new Error('Failed to fetch')],
    ['a value that is not an error', { message: 'Failed to fetch dynamically imported module' }],
    ['nothing', undefined],
  ])('ignores %s', (_, error) => {
    expect(isChunkLoadError(error)).toBe(false)
  })
})
