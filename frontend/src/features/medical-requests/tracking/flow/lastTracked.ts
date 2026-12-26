/**
 * The request last opened in steps 2 to 4 in this page load, so step 1's stepper leads back to it. In memory only; the
 * server still decides whether the user can open it.
 */
let last: number | null = null

export function rememberTracked(id: number | null): void {
  last = id
}

export function lastTracked(): number | null {
  return last
}
