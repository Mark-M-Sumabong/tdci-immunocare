import { defineConfig } from 'vitest/config'

// Platform hardening, Module 3 (platform-hardening.md, section 2.3): unit tests of pure helpers, next to the file as
// *.test.ts or *.test.tsx. No DOM yet (Q3). The time zone is fixed to the users' (UTC+8, no daylight saving), so date helpers are
// tested off UTC and give the same results on every machine and in CI.
export default defineConfig({
  test: {
    include: ['src/**/*.test.{ts,tsx}'],
    environment: 'node',
    env: { TZ: 'Asia/Manila' },
  },
})
