export type HealthResponse = {
  status: string
}

export const HEALTH_TIMEOUT_MS = 10_000

/**
 * Calls the API availability endpoint through the Vite /api proxy.
 * Rejects on network failure, timeout, non-success status or an unexpected body.
 */
export async function getApiHealth(signal: AbortSignal): Promise<HealthResponse> {
  const response = await fetch('/api/health', {
    headers: { Accept: 'application/json' },
    signal: AbortSignal.any([signal, AbortSignal.timeout(HEALTH_TIMEOUT_MS)]),
  })

  if (!response.ok) {
    throw new Error(`The API responded with HTTP ${response.status}.`)
  }

  const body: unknown = await response.json()
  if (typeof body !== 'object' || body === null || typeof (body as HealthResponse).status !== 'string') {
    throw new Error('The API returned an unexpected response.')
  }

  return body as HealthResponse
}
