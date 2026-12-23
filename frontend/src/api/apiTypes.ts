import type { components } from './generated/schema.d.ts'

/**
 * The API's types, generated from its OpenAPI description (platform-hardening.md, 2.4): `npm run api:types` after the
 * backend's description changes. CI fails when either file is out of date.
 */
export type ApiSchemas = components['schemas']

/**
 * An API type with some fields narrowed to what the frontend knows more precisely: a union of known values where the API
 * sends `string`, for example. Fails to compile when a narrowed field no longer exists in the API's type, or when the
 * narrower type no longer fits the API's, so a backend change can't slip past a hand-written override.
 */
export type Narrow<T, U extends { [K in keyof U]: K extends keyof T ? T[K] : never }> = Omit<T, keyof U> & U

/** The element type of an array type. */
export type ItemOf<T> = T extends readonly (infer Item)[] ? Item : never
