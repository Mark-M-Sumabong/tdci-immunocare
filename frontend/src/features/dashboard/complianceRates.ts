/** A certificate type that someone needs. */
export type ComplianceRate = {
  /** Its code in lower case, e.g. "medical-certificate". */
  key: string
  label: string
  /** Of the crew who need it, the share with a valid one, in percent (0–100). */
  percent: number
}
