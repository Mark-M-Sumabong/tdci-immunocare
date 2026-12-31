import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../auth/permissions.ts'
import { hasText } from '../../i18n/i18n.ts'
import { CertificateTypesCard, ExpiryMonthsCard } from './CertificateCharts.tsx'
import { CertificateFilterBar } from './CertificateFilterBar.tsx'
import { PanelActions, PanelSections } from './CertificatePanel.tsx'
import { applyMonth, applyPreset, filtersOf, readCertificateQuery, type CertificateQuery } from './certificateQuery.ts'
import { certificateRights } from './certificateRights.ts'
import { keyedRows } from './certificateRows.ts'
import { EmptyList } from './CertificatesPage.tsx'
import { CertificateTable } from './CertificateTable.tsx'
import { CertificateTiles } from './CertificateTiles.tsx'
import { mockCertificateServices, sampleRows, sampleSummary } from './services/certificateMocks.ts'
import { CERTIFICATE_PRESETS, CERTIFICATE_STATUSES, RENEWALS } from './types.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const services = mockCertificateServices()

describe('the tiles', () => {
  const tiles = (search: string) =>
    renderToStaticMarkup(<CertificateTiles summary={{ value: sampleSummary, busy: false, error: null, retry: nothing }} query={readCertificateQuery(search)} onApply={nothing} />)

  it('show certificates and crew, and mark the one applied', () => {
    expect(words(tiles(''))).toContain('2 To Renew 1 crew member')
    expect(tiles('')).toMatch(/aria-pressed="true"[^>]*>(?:(?!<button).)*To Renew/)
    expect(tiles('?q=ana')).not.toContain('aria-pressed="true"')
  })

  it('equal the rows they open, like each month', async () => {
    const total = async (query: CertificateQuery) =>
      (await services.list({ ...filtersOf(query, sampleSummary.today), sort: 'expiry', page: 1, pageSize: 10 })).total
    const figures = { 'to-renew': 'toRenew', expired: 'expired', expiring: 'expiring', next: 'next', renewing: 'renewing', missing: 'missing' } as const
    const start = readCertificateQuery('?q=x&position=Cook')
    for (const preset of CERTIFICATE_PRESETS) expect(await total(applyPreset(start, preset))).toBe(sampleSummary[figures[preset]].certificates)
    for (const month of sampleSummary.months) expect(await total(applyMonth(start, month))).toBe(month.certificates)
  })
})

describe('the charts', () => {
  it('name each month with its days and figure, and the years', () => {
    const html = renderToStaticMarkup(<ExpiryMonthsCard months={sampleSummary.months} isShown={(month) => month.from === '2027-01-01'} onChoose={nothing} />)
    expect(html).toContain('aria-label="Jan 1, 2027 to Jan 31, 2027: 1 certificate"')
    expect(html.match(/aria-pressed="true"/g)).toHaveLength(1)
    expect(words(html)).toContain('Dec 2026 1 Jan 2027 1 Feb ')
  })

  it('show valid out of needed, and say when there is nothing', () => {
    expect(words(renderToStaticMarkup(<CertificateTypesCard types={sampleSummary.types} />))).toContain('Medical Certificate 50.0% 1 of 2')
    expect(words(renderToStaticMarkup(<CertificateTypesCard types={[]} />))).toContain('No certificate is required')
    expect(words(renderToStaticMarkup(<ExpiryMonthsCard months={[]} isShown={() => false} onChoose={nothing} />))).toContain('No required certificate ends')
  })
})

describe('the list', () => {
  const table = (rows = sampleRows) =>
    renderToStaticMarkup(
      <CertificateTable rows={keyedRows(rows)} total={rows.length} page={1} pageSize={10} busy={false} sort="expiry" onSort={nothing} onPage={nothing} openKey={null} onOpen={nothing} empty="None" />,
    )

  it('says what ends when, and what is in progress', () => {
    const said = words(table())
    expect(said).toContain('Medical Certificate Expired Dec 27, 2026 3 days ago Renewal late IMC-REQ-2026-000042 Clinic Scheduled · Target Dec 28, 2026 Jan 11, 2027 In 12 days')
    expect(said).toContain('Special Exam Not required Valid No expiry')
    expect(said).toContain('Vaccination / Immunization Missing —')
  })

  it('has no link for a request the user may not open', () => {
    const html = table([sampleRows[1]])
    expect(words(html)).toContain('In progress')
    expect(html).not.toContain('href')
  })

  it('gives two alike certificates of one person their own rows', () => {
    const keys = keyedRows([sampleRows[3], sampleRows[3], sampleRows[4]]).map((row) => row.key)
    expect(new Set(keys).size).toBe(3)
  })

  it('leads out of an empty tile', () => {
    const empty = (search: string) => words(renderToStaticMarkup(<EmptyList query={readCertificateQuery(search)} onShowAll={nothing} />))
    expect(empty('')).toContain('Nothing to renew')
    expect(empty('?q=ben')).toMatch(/No certificate matches.*Look in all certificates/)
    expect(empty('?preset=all&q=ben')).not.toContain('all certificates')
  })
})

describe('the panel', () => {
  const [{ crew: ana }] = sampleRows
  const sections = async (crewId: number, ...permissions: string[]) =>
    renderToStaticMarkup(<PanelSections view={await services.crew(crewId)} rights={certificateRights(permissions)} onRequest={nothing} />)
  const actions = (...permissions: string[]) => words(renderToStaticMarkup(<PanelActions crew={ana} rights={certificateRights(permissions)} />)).trim()

  it('shows the joining, each certificate and its renewal', async () => {
    const said = words(await sections(1))
    expect(said).toContain('MV Sample Star, Jan 11, 2027 · In 12 days')
    expect(said).toContain('Issued Dec 27, 2025 · Valid until Dec 27, 2026 · 3 days ago Renewal late IMC-REQ-2026-000042')
    expect(said).toContain('Doesn’t block joining')
    expect(said).toContain('Only required certificates are shown.')
    expect(words(await sections(2))).toContain('In progress You don’t have access to its request.')
  })

  it('offers a request only where one is needed, by who may ask', async () => {
    expect(await sections(1)).not.toContain('<button')
    const html = await sections(2, Permission.MedicalRequestsCreate, Permission.CrewRecordsView)
    // Ben's medical is being renewed in time, and no request gives his exam.
    expect(html.match(/<button/g)).toHaveLength(1)
    expect(html).toContain('aria-label="Request Medical: Vaccination / Immunization"')
    expect(html).not.toContain('Only required')
    expect(await sections(1, Permission.MedicalRequestsCreate)).toContain('aria-label="Request Renewal: Medical Certificate"')
  })

  it('opens the record and the upload only for those who may', () => {
    expect(actions(Permission.MedicalRequestsCreate)).toBe('')
    expect(actions(Permission.CrewRecordsView)).toBe('Open Medical Record')
    expect(actions(Permission.CrewRecordsView, Permission.CrewRecordsEdit)).toBe('Open Medical Record')
    expect(actions(Permission.CrewRecordsView, Permission.CrewRecordsEdit, Permission.CrewRecordsViewClinical)).toBe('Open Medical Record Upload Certificate')
    expect(actions(Permission.CrewRecordsView, Permission.CrewRecordsUploadCertificate, Permission.CrewRecordsViewClinical)).toBe('Open Medical Record Upload Certificate')
    expect(certificateRights([Permission.PemeView]).export).toBe(false)
  })
})

describe('the filter bar', () => {
  const bar = (search: string) =>
    renderToStaticMarkup(
      <CertificateFilterBar query={readCertificateQuery(search)} today={sampleSummary.today} options={null} optionsError={false} onChange={nothing} onReset={nothing} />,
    )

  it('names what is applied, and keeps a choice whose name isn’t known', () => {
    expect(words(bar(''))).toContain('Showing: To Renew')
    expect(words(bar('?preset=all'))).not.toContain('Showing')
    expect(words(bar('?preset=all&required=true'))).toContain('Showing: required certificates only')
    expect(bar('?type=OLD_TYPE')).toContain('<option value="OLD_TYPE" selected="">')
  })
})

it('every code has a text', () => {
  const keys = [...CERTIFICATE_STATUSES.map((code) => `status.${code}`), ...RENEWALS.map((code) => `renewal.${code}`), ...CERTIFICATE_PRESETS.map((code) => `tiles.${code}`)]
  expect(keys.filter((key) => !hasText(`peme.${key}`))).toEqual([])
})
