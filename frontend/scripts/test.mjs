// Runs Vitest (npm test). On Windows, Vitest started from a folder spelled with a lower-case drive letter ("e:\...",
// as VS Code terminals often are) loads itself twice and every test fails with "Cannot read properties of undefined
// (reading 'config')". Starting it from the same folder with an upper-case drive letter avoids that.
import { spawnSync } from 'node:child_process'
import { join } from 'node:path'

const cwd = process.cwd().replace(/^[a-z]:/, (drive) => drive.toUpperCase())
const result = spawnSync(process.execPath, [join(cwd, 'node_modules', 'vitest', 'vitest.mjs'), 'run', ...process.argv.slice(2)], {
  cwd,
  stdio: 'inherit',
})
process.exit(result.status ?? 1)
