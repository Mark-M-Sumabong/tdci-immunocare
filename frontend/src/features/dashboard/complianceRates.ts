export type ComplianceRate = {
  key: 'peme' | 'certificate' | 'vaccination' | 'training'
  label: string
  /** Share of crew compliant, in percent (0–100). */
  percent: number
}
