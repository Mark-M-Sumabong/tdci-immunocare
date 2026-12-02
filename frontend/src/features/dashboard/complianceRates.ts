export type ComplianceRate = {
  key: 'peme' | 'certificate' | 'vaccination' | 'training'
  label: string
  /** Share of crew compliant, in percent (0–100). */
  percent: number
}

/**
 * Sample compliance rates from the dashboard mockup.
 * Module 7 will load these from the API.
 */
export const sampleComplianceRates: ComplianceRate[] = [
  { key: 'peme', label: 'PEME Completion', percent: 96.2 },
  { key: 'certificate', label: 'Medical Certificate Validity', percent: 98.1 },
  { key: 'vaccination', label: 'Vaccination / Immunization', percent: 94.7 },
  { key: 'training', label: 'Training Medical Fit', percent: 97.4 },
]
