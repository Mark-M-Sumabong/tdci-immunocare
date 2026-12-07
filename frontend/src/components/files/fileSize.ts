const formats = {
  byte: new Intl.NumberFormat('en', { style: 'unit', unit: 'byte', unitDisplay: 'long', maximumFractionDigits: 0 }),
  kilobyte: new Intl.NumberFormat('en', { style: 'unit', unit: 'kilobyte', unitDisplay: 'short', maximumFractionDigits: 0 }),
  megabyte: new Intl.NumberFormat('en', { style: 'unit', unit: 'megabyte', unitDisplay: 'short', maximumFractionDigits: 1 }),
} as const

/** 2516582 → "2.4 MB", 251904 → "246 kB", 512 → "512 bytes". Binary multiples (1 MB = 1024 × 1024 bytes), as the limits are. */
export function formatFileSize(bytes: number): string {
  if (bytes < 1024) {
    return formats.byte.format(bytes)
  }
  if (bytes < 1024 * 1024) {
    return formats.kilobyte.format(Math.round(bytes / 1024))
  }
  return formats.megabyte.format(bytes / (1024 * 1024))
}
