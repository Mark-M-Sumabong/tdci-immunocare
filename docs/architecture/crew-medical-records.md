# Crew Medical Records: records hub and Create Medical Record wizard

**Status:** Module 0 approved 2026-12-29, all recommendations included. Parts A to C (modules A1 to C2) are built. Part D, the verification, was finished 2026-12-30: [section 8](#8-verification-part-d). [Section 7](#7-what-is-built) says what each module holds. The three grants (Q13) were approved 2026-12-29.

Two features share this document:

- **The hub** at `/crew-medical-records`: tiles, compliance, filters, a table, a preview panel, exports.
- **The wizard** at `/crew-medical-records/new`: five steps that create, update or add to a crew member's record.

They are built in four parts, with a review after each: A foundation, B hub, C wizard, D verification.

The Quick Access actions (certificate dialog, record updates, medical summaries, deployment clearances) are in [sections 9 to 14](#9-quick-access-actions-module-0). Module 0 was approved 2026-12-31; [section 14](#14-quick-access-actions-what-is-built) says what is built.

The Compliance Report and Medical History Review are in [sections 16 to 20](#16-compliance-report-and-medical-history-review-module-0). Part A, the Compliance Report, is built: [section 20](#20-compliance-report-what-is-built). Parts B to D hold clinical history and wait for the DPO's and the medical lead's approval of [section 18](#18-clinical-history-for-dpo-and-medical-approval).

## 1. Audit of the repository (2026-12-28)

### 1.1 The task's prerequisites

Everything needed is present, so nothing blocks the start. Some of it has another name.

| The task asks for | What the repository has | Used as |
|---|---|---|
| Medical request wizard, detail page and tabs | Built | Reused; the wizard needs one addition ([C-3](#3-changes-to-existing-behaviour-each-needs-approval)) |
| Results, clearance, validity rules, clinical access | `ClearanceRules`, `ClearanceValidityRules` (12 months, at most 24), `view-clearance` and `view-clinical-documents` | Reused |
| Fit-to-Work / Final and the crew-level clearance | `RequestFinalizationSession.FinalizeAsync` writes `CrewMedicalClearances` in the finalize transaction | Extended (decision 2) |
| Hub components | `KpiTile`, `DonutChart`, `SelectableTable`, `StatusBadge`, `CsvWriter` | Reused |
| `SidePreviewPanel`, `FileDropzone`, `ImpactChecklist`, `FilePreviewModal` | `DetailPanel`, `FileDropZone`, `StatusChecklist`, `FilePreviewDialog` | Reused under their own names |
| `RestrictedPlaceholder` | No shared component; each card draws its own notice | A small new shared component |
| Attachments | `AttachmentFileInspector`, `IAttachmentScanner`, `IFileStorage`, `DocumentTypes` with a sensitivity | Reused; the table can't be (finding 5) |
| Audit | `AuditLogs` (every change, same transaction), `AccessLogs` (reads and refusals) | Reused. The request journal and versions belong to requests only |
| Outbox and in-app notifications | Built | Extended (finding 6) |
| `AGENTS.md`, Level 3 evaluator, module availability check | None exists | `docs/architecture/*` and `[RequirePermission]`, as for every earlier feature. A module's `.view` permission is its availability check |

### 1.2 Findings that shape the decisions

1. **The crew data is much smaller than the mockup.** `CrewMembers` holds the crew ID, name, position, joining date and active flag. `CrewDeployments` adds the vessel, position, joining date and status. **No table has** date of birth, nationality, gender, civil status, employer, contract period, crew type or a photo. Nothing imports crew data, and no screen edits it.
2. **Two inputs of the requirements matrix don't exist.** There is no vessel type and no crew type. The vessel's flag state exists but is empty until someone fills it in. The rank is free text.
3. **`MR-YYYY-NNNNN` is already taken.** Every medical request draft has a number like `MR-2026-001935`. A medical record called `MR-2026-01248` would look like one.
4. **`CrewMedicalClearances` has one row per finalized request**, with the outcome and validity. Only one screen reads it: the approval check "is a medical due?".
5. **An attachment must belong to a medical request.** `MedicalRequestAttachments.MedicalRequestId` is required, and many queries rely on it.
6. **A notification must be about a medical request.** `InAppNotifications.MedicalRequestId` is required too.
7. **HEIC isn't accepted anywhere.** Uploads are PDF, JPEG or PNG, recognised by their content. Most browsers can't preview HEIC, and converting it needs a new package.
8. **The dashboard uses demo tables** (`MedicalCertificates`, `MedicalCases`, `CrewMember.Readiness`). They have no issuer, file or outcome, and nothing real writes them.
9. **Real records will be few at first.** Only requests finalized through the Final stage can be backfilled. In the development database, nearly every one of the crew will show "No Record" and "Non-Compliant". That is correct, not a fault.
10. **Two permissions already exist:** `crew-records.view` and `crew-records.edit`. The Medical Officer holds both. The Crewing Officer deliberately holds neither.
11. **The request wizard can't be prefilled.** It opens empty or with a saved draft (`TODO(follow-up-prefill)`). There is also no "Renewal" purpose.
12. **Existing gap: restriction texts reach the general audit log.** `ChangeHistoryInterceptor.Masked` doesn't list `RestrictionSummary`, so by the code its text is stored in `AuditLogs.Changes`, readable with `audit.view` (Administrator only). [Decision R13](medical-request-detail.md) says it shouldn't be. Found by reading the code, not by looking at data. This module would store more of the same text, so it should be fixed first ([C-1](#3-changes-to-existing-behaviour-each-needs-approval)).

## 2. Decisions

### Decision 1: data model

| Table | Holds | Main rules |
|---|---|---|
| `CrewMedicalProfiles` | One row per crew member: the current entry, medical status, and the dates that decide compliance (decision 3) | Unique (client, crew). Locked by every command that changes the crew member's records |
| `MedicalRecordEntries` | One row per event: kind, record number, purpose, coverage, exam date, clinic or external provider, physician and license number, outcome, restriction summary, notes, linked request, source, status, `SupersedesEntryId`, final review notes, who confirmed | An Active entry never changes except to become Superseded |
| `CrewCertificates` | Entry, crew member, type, issuer, number, issue date, expiry date, outcome, file, `ReplacedById`, withdrawn when, by whom and why | The status is never stored |
| `CrewCertificateTypes` | Lookup: code, name, sort order, whether it needs an expiry or an outcome, default and maximum months | Seeded, marked for review |
| `CrewRecordAttachments` | Supporting files and certificate files uploaded here | Its own table because of finding 5. The same inspector, scanner, storage, limits and document types |
| `CertificateRequirements` | The requirements matrix (decision 3) | Seeded, marked for review |
| `RecordUpdateRequests`, `RecordUpdateReasons` | Reason, optional due date, assignee, status Open, Fulfilled or Cancelled | One open request per crew member |

- **Entry kinds:** `MedicalRecord` (the wizard, or a finalized request) and `CertificateFiling` (Upload Certificate: certificates only). A filing has no outcome and never changes the medical status.
- **Sources:** `Manual`, `MedicalRequest`, `Import`. Nothing writes `Import` yet; the development seed uses `Manual`.
- **Statuses:** `Draft`, `Active`, `Superseded`. A draft is visible only to its author.
- **A new exam doesn't supersede an older one.** Each exam is its own Active entry, so the history stays complete. Only an update, or a duplicate of the same exam (decision 2), supersedes an entry.
- **A new certificate replaces the earlier one of the same type**, except Other Certificates. The old one stays in the history.
- **Certificates outlive their entry.** Superseding an entry doesn't touch its certificates. Each is replaced or withdrawn on its own.
- **Medical status** comes from the latest active `MedicalRecord` entry by exam date: Fit to Work, Fit with Restrictions, Unfit or Pending Update (outcome Pending). **Of two exams on the same day the stricter one decides** (Unfit, then Pending, then Fit with Restrictions, then Fit to Work), whichever was finalized last; correcting the stricter record lifts it. With no entry it is No Record.
- An open update request shows as a separate mark. It never hides "Unfit".

The new lookup is called `CrewCertificateType` because the dashboard's demo data already uses `CertificateType`.

### Decision 2: finalizing a medical request

**Recommended: yes, finalizing also writes the record, in the same transaction.** If the record can't be written, nothing is finalized.

- **`CrewMedicalClearances` stays and is written exactly as today.** It is the request's own receipt: a finalized request is closed, so the row can't drift. This module reads only its own tables. Moving the approval check to the new tables can come later.
- **The entry** copies the purpose, exam date, clinic, outcome, restriction summary and request link. Its source is `MedicalRequest`. The physician stays empty, because requests don't record one.

| The request's purpose | Record purpose | Certificates, only when cleared |
|---|---|---|
| PEME | PEME | Medical Certificate and Fit-to-Work Clearance |
| PERIODIC, FIT-TO-WORK | Periodic Medical | Medical Certificate (PERIODIC only) and Fit-to-Work Clearance |
| VACCINATION | Others: Vaccination | Vaccination / Immunization |
| DIAGNOSTIC | Others: Diagnostic Tests | Special Exam / Diagnostics |
| OTHER | Others | Other Certificate |

- Issue date is the results' release date, expiry is Valid Until, issuer is the clinic. The number stays empty. The mapping is marked for medical review.
- **Files aren't copied.** The certificate points at the request's document: the clearance certificate, or the Fit-to-Work assessment when there is one.
- **Not Cleared** writes an entry with the outcome Unfit and no certificate.
- **A VACCINATION or DIAGNOSTIC request doesn't change the medical status**, because it isn't a fitness exam: it must not hide an earlier Unfit. The exception is Not Cleared, which still counts as Unfit, for safety.

**Duplicates**

| Situation | What happens |
|---|---|
| The request already has an entry | A unique index allows one current entry per request. A manual entry linked to it is refused: 409 `record-exists`, with the existing record's number |
| Manual entry for the same crew member, exam date and clinic as an active one | Validation fails and offers Update Record instead |
| Manual entry with the same crew member and exam date, but another clinic | Validation warns |
| A manual entry exists first and the request is finalized afterwards | **Finalizing never fails because of it.** The request's entry supersedes the manual one, and its matching certificates replace the manual ones |

"The same exam" always means the same crew member, exam date and clinic.

**Backfill.** One entry and its certificates per existing `CrewMedicalClearances` row, oldest first, so later certificates replace earlier ones. Running it twice changes nothing. Older Completed requests without results are left out: they have no outcome to record.

### Decision 3: requirements and compliance

**Matrix.** A `CertificateRequirements` row says: this certificate type is required, critical or not, when a condition holds. The conditions reuse `ConditionRule`, the engine behind Conditional documents, with rank, crew assignment, vessel type and flag state as inputs.

- **An unknown input never makes someone non-compliant.** The requirement shows "To be confirmed" and doesn't count, as for documents. Until vessel types and flag states are filled in, conditional rows have no effect.
- **Seed, for business and medical review:**

| Certificate type | Required | Critical | Months (default / maximum) |
|---|---|---|---|
| Medical Certificate | Everyone | Yes | The existing validity rule: 12 / 24 |
| Fit-to-Work Clearance | Everyone | Yes | The existing validity rule: 12 / 24 |
| Vaccination / Immunization | Flag state PA (the example documents already use) | No | None; the expiry is optional |
| Drug & Alcohol Test | Not seeded | | None; the expiry is optional |
| Special Exam / Diagnostics | Not seeded | | None; the expiry is optional |
| Other Certificates | Not seeded | | None; the expiry is optional |

**Certificate status**, on the client's date:

| Status | When |
|---|---|
| Valid | Expiry more than 30 days away, or no expiry |
| Expiring | Expiry from today up to and including day 30. It still counts as valid |
| Expired | Expiry before today. The expiry date is the last valid day, as for clearances |
| Missing | Required, and there is no usable certificate |

A certificate whose outcome isn't acceptable (a positive drug test, say) doesn't meet its requirement. Without clinical access it reads "Missing", like having none. Clinical users see "Problem found".

**An Unfit outcome ends an earlier Fit-to-Work Clearance.** Without this rule, a crew member found unfit in June would still count under Valid Clearances because of a certificate from January. The certificate is marked withdrawn in the same transaction, for a manual entry and a finalized request alike. The crew member is then Non-Compliant until cleared again. For the medical officer to confirm.

**Compliance**

| Result | When |
|---|---|
| Non-Compliant | A critical requirement is Expired or Missing |
| Action Required | Otherwise, a requirement is Expiring, or a non-critical one is Expired or Missing |
| Compliant | Otherwise |

The task calls "required and missing" Non-Compliant and "non-critical and missing" Action Required. The critical flag is what separates them.

**Deployment readiness** uses the existing words, checked in this order:

1. Not Ready: no record, or the outcome is Unfit or Pending.
2. Expired: a critical certificate has expired.
3. Not Ready: a critical certificate is missing.
4. Ready with Restrictions: the outcome is Fit with Restrictions.
5. Ready for Onboarding.

**Where it is worked out: dates on the profile, the status in the query.** The profile stores what only a change can move: whether a critical or non-critical requirement is missing, and the earliest critical, non-critical and overall expiry. The query compares those dates with today.

- The list can then filter, sort and page in the database, and nothing goes stale at midnight. No background job is needed.
- The profile is recalculated in the transaction that changes an entry or certificate.
- Assignments, vessels and requirements have no screens. After they change in the database, `--rebuild-crew-profiles` recalculates every profile. The migration step runs it too.
- *Alternative:* evaluate everything in memory on each read with a short cache. It needs no stored dates, but every page of the list would load all the crew.

### Decision 4: personal data

| Mockup field | In the data? | Purpose | Recommendation |
|---|---|---|---|
| Crew ID, full name | Yes | Identify the right person | Show |
| Rank / position | Yes | Requirements | Show |
| Vessel / assignment | Yes | Requirements, deployment | Show |
| Crew type | No | Requirements | Show what the assignment says: Onboard, Joining, or No current assignment. **Not "Shore-based"**: nothing records it |
| Date of birth, age | No | Shorter validity for young crew | **Leave out until a source exists.** It is the one missing field with a medical use. Add it later as a master-data task |
| Nationality | No | None: the flag state is the vessel's, not the person's | **Drop** |
| Gender | No | None: no rule uses it | **Drop** |
| Civil status | No | None | **Drop** |
| Employer, contract period | No | None for health records | **Drop** |
| Photo | No | Convenience only | **Drop**; initials, as everywhere (`TODO(photo)`) |

- **No "Missing in master data" marker for fields no table has.** It would appear for every crew member forever. The marker is used for a real gap: no current vessel or assignment.
- Master fields are read-only here, and the server ignores them if sent.
- **Needs the Data Protection Officer and medical officer:** the retention period, encryption at rest ([P0-5](production-readiness-review.md)), and which test types may be recorded at all. HIV status in particular has its own Philippine law (RA 11166), so no such type is seeded.

### Decision 5: access

| Task name | Code | Today |
|---|---|---|
| ViewCrewMedicalRecords | `crew-records.view` | Exists; Medical Officer |
| ManageCrewMedicalRecords | `crew-records.edit` | Exists; Medical Officer |
| ViewClinicalRecords | `crew-records.view-clinical` | New |
| RequestRecordUpdate | `crew-records.request-update` | New |
| ExportCrewRecords | `crew-records.export` | New |

Clinical access is a permission of its own. Holding `medical-requests.view-clinical-documents` for requests doesn't open a person's whole history.

| What | `view` | + `view-clinical` |
|---|:-:|:-:|
| Crew ID, name, rank, vessel | ✓ | ✓ |
| Medical status, compliance, readiness, next expiry | ✓ | ✓ |
| Certificate type, status, issue and expiry dates | ✓ | ✓ |
| Certificate issuer, number, outcome and file | | ✓ |
| Medical History: entries, purpose, clinic, physician, restriction summary, notes | | ✓ |
| Examinations: each exam, with its tests when it came from a request | | ✓ |
| Attachments, hospitalization and incident files | | ✓ |

- Without clinical access those fields are absent from the response, and the three tabs answer `{ "restricted": true }`.
- **The medical status includes "Unfit"** at the status level, as the task's table asks. The reason is never shown there.
- **The wizard, in every mode, needs `edit` and `view-clinical`.** It shows and records clinical data, so `edit` alone could not finish it.
- Request Record Update needs `view` and `request-update`. Request Renewal needs `view` and `medical-requests.create`.
- Everyone with `view` sees all the company's crew. Crew members don't belong to a unit, so there is no team scope.
- **No role gets a new permission from this task.** Administrator has every permission by definition. Because the Medical Officer already holds `crew-records.view`, that role sees the hub's status level as soon as it is released. **Approved separately 2026-12-29:** the Medical Officer gets `view-clinical`, `request-update` and `export`. Nobody else does; the Crewing Officer stays without access.

### Decision 6: OCR

**No OCR.** Certificates are typed in; `TODO(ocr)` marks the place. No document is sent to any outside service.

If it is wanted later, there are two options: an engine on your own servers, or a service inside your own cloud tenancy. The Data Protection Officer would first need answers on where files are processed, whether they are kept or used for training, the processing agreement, and who checks the result.

### Decision 7: validation

The server runs the rules on demand, and again when the record is created. Each gives `pass`, `warn` or `fail` with a message key. Any `fail` blocks creating.

| Rule | Fail | Warn |
|---|---|---|
| `file-format` | Not PDF, JPEG or PNG by content, damaged, password-protected, or over 10 MB | |
| `dates` | Issue date in the future; expiry before the issue date; exam date in the future | Already expired |
| `validity` | Expiry later than issue date plus the type's maximum | |
| `duplicate` | Same type and number with overlapping validity; the same file twice in the record | Same type, no number, overlapping validity |
| `conflict` | A valid Fit-to-Work certificate with an Unfit outcome in this record | A newer active entry has another outcome |
| `same-exam` | Same exam date and clinic as an active entry | Same exam date, another clinic |
| `crew-match` | The crew member is inactive or not in this company | The assignment changed since the draft was started |
| `completeness` | A coverage item chosen in Step 1 has nothing filed for it | A certificate the matrix requires is still missing |

- **Different from the task:** an expired certificate is a warning, not a failure. Old certificates are a legitimate part of a history, and compliance still shows them as Expired.
- Completeness is the share of the chosen coverage items that have something filed. "Hospitalization / Incident" can also be answered "None to declare".
- "Crew match" compares records in ImmunoCare. It can't tell whether the file names the right person, and the screen says so. The confirmation box covers that.
- **No text claims that a certificate is authentic.**

### Decision 8: update mode

- **Update Record** starts a draft from the current entry. Creating it makes a new Active entry and marks the old one Superseded, in one transaction. Drafts are edited in place.
- The superseded entries are the record's versions, and `AuditLogs` holds who changed what. The request's version tables aren't used.
- If the old entry was superseded meanwhile, creating answers 409 `stale-record`.
- The certificates are listed. Each can be kept, replaced, or withdrawn with a reason. Nothing is deleted.
- An entry that came from a medical request can be updated too. The new one keeps the request link, and the request itself never changes.
- **Upload Certificate** opens Step 3 for a chosen crew member, then steps 4 and 5.

### Decision 9: record number

**`CMR-2026-000123`**, not the task's `MR-2026-00123` (finding 3). Six digits, like the other numbers.

It uses the existing `RequestNumberCounters` with a new series, `CMR`. The number is taken when the record is created, inside that transaction, so concurrent creations can't share one and drafts leave no gaps.

### Decision 10: dashboard

All figures count active crew of the company, on the client's date. The date range defaults to the last 30 days and is compared with the same number of days before it.

| Tile | Definition | Click |
|---|---|---|
| Total Crew Records | Active crew, with "{n} with a record" below | Clears the filters |
| Valid Clearances | Crew with a Fit-to-Work Clearance valid today; count and % | That filter |
| Expiring Soon | Crew with a required certificate that is Expiring | That filter |
| Pending Updates | Crew with an open update request | That filter |
| Fit-to-Work Rate | Crew whose status is Fit to Work or Fit with Restrictions **and** whose clearance is valid, out of all crew | Medical status |
| **Avg. Renewal Gap** | For certificates renewed in the range: the average days between the old expiry and the new issue date. On time counts as 0; "—" with no renewals | None |

- The tiles count crew members, so each equals the number of rows its filter shows.
- **Trends compare the end of the range with the end of the previous one**, from the records' own dates. Renewal Gap compares the two periods. Past figures use today's requirements, assignments and active crew, because older ones aren't kept.
- **Compliance donut:** the three results as shares of active crew. The target is a company setting, seeded as 95% for review.
- **Certificate bars:** per type, crew with a valid one out of the crew who need it. A type nobody needs shows "Not required" instead of 0%.
- **Insights** are fixed rules over these figures. "No critical record issues detected" appears only when nobody is Non-Compliant.
- The figures are cached for 60 seconds per company, as in Team Requests. The status texts and filters aren't cached.

### Decision 11: Request Renewal and Request Record Update

**Request Renewal** opens the request wizard with the crew member and purpose filled in, and saves the link when the draft is first saved.

- **Different from the task: no new "Renewal / Revalidation" purpose for medical requests.** The purpose of the expiring record is used (a PEME renews a PEME), or Periodic if there is none. Packages, required final documents and process texts hang on the purpose, so a new one would start without them and a renewed PEME would skip its document checks.
- "Renewal / Revalidation" is still a purpose of a **record** in the wizard's Step 1.

**Request Record Update** is a dialog: reason (list only), optional due date, assignee.

- **Reasons (seed):** `certificate-expiring`, `certificate-missing`, `information-outdated`, `document-unreadable`, `other`. There is no free text, so no medical detail can be typed.
- The assignee must be an active user who can use the wizard. They get an in-app notice.
- The outbox event `CrewRecordUpdateRequested` carries ids only.
- A record created or updated for that crew member can fulfil the open request; the wizard asks. The requester or anyone with `edit` can cancel it.

### Decision 12: exports and reports

| | Contents | Format |
|---|---|---|
| **Export Records** | Crew ID, name, rank, vessel, medical status, compliance, next expiry, and each certificate type's status and expiry | CSV, at most 5,000 rows, otherwise 400 `export-too-large` |
| **Compliance Report** | The donut, bars and tiles for the range. Figures only, no names | CSV |
| **Generate Medical Summary** | Replaced by E4 (C-12): a saved summary with its own page, PDF and permission | |

- **The export is the same with clinical access:** no issuer, number, outcome or restriction. A file leaves the app's control.
- **No PDF library**, as decided before: `TODO(pdf)`.
- `CsvWriter` already protects against formulas. All three need `export` as well as `view`, and each writes its access entry **before** anything is sent.

### Smaller rules

- **HEIC isn't accepted** (finding 7). The dropzone says PDF, JPG or PNG, at most 10 MB.
- **At most 20 files per record.** Requests allow 10; a record can hold several certificates and reports.
- **Audit:** `AuditLogs` records each change in the same transaction. Reads, downloads, exports and refusals go to `AccessLogs`. Refusals are written on their own, so they survive a rollback.
- **Masked in the change history:** restriction summary, notes, final review notes, physician, license number, external provider, certificate issuer and number, outcome, the texts of Others, file name and storage key. New masks apply to this module's tables only, because columns with these names exist elsewhere. C-1 is the one exception.
- **Search text is never logged**, only that there was one.
- **Another company's crew member answers 404.**

## 3. Changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| C-1 | **Mask `RestrictionSummary` in the change history**, for requests too. New entries only: the audit log can't be rewritten | Finding 12 |
| C-2 | **Finalizing a request also writes the medical record** in the same transaction. Its answer, checks, outbox event and `CrewMedicalClearances` row stay the same | Decision 2 |
| C-3 | **The request wizard can start with a crew member and purpose**, and saving a draft accepts an optional `renewsRecordId`, kept in a link table. Opening it normally doesn't change | Request Renewal |
| C-4 | `InAppNotifications.MedicalRequestId` may be empty when a notice is about a crew record. The bell shows and opens those notices | Finding 6 |
| C-5 | `RequestNumberCounters` accepts the series `CMR` | Decision 9 |
| C-6 | The menu's Crew Medical Records gets sub-pages: All Records, and Medical History, Certificates & Clearances and Record Requests as "Coming soon" | The task |

**The dashboard stayed as it was** in this module. Since Workforce Readiness, part C, its readiness and compliance come from these records too, by the same rules ([workforce-readiness.md](workforce-readiness.md), section 14).

## 4. Contract

The base address is `/api/crew-medical-records`. Every endpoint needs `crew-records.view` plus what the table says. Commands that create something need an `Idempotency-Key`. Errors are problem details, as elsewhere.

| Endpoint | Also needs | Notes |
|---|---|---|
| `GET /` | | `q`, `status`, `vessel` (id), `certificateType`, `expiryWithin` (`expired`, `30`, `60`, `90`), `compliance`, `preset` (a tile), `sort`, `page`, `pageSize`. Answers rows and the total |
| `GET /filters` | | Vessels and certificate types for the filters |
| `GET /dashboard?from=&to=` | | Tiles with trends, donut, bars, insights. At most 366 days, by default the last 30, never in the future |
| `GET /{crewId}/preview?tab=` | | `certificates`, or with clinical access `history`, `examinations`, `attachments`; otherwise `{ "restricted": true }` |
| `GET /{crewId}/files/{fileId}/content` | `view-clinical` | Streams the file; logged first |
| `GET /{crewId}/certificates/{certificateId}/content` | `view-clinical` | The same, also when the file belongs to a medical request |
| `GET /export.csv` | `export` | The list's filters, or `ids` for up to 200 selected crew members. At most 5,000 rows |
| `GET /compliance-report?from=&to=` | `export` | CSV |
| `GET /update-request-options` | `request-update` | The reasons, and the users who can be asked |
| `POST /{crewId}/update-requests` | `request-update` | `{ reasonCode, dueDate?, assigneeUserId }`; 409 `update-request-open` |
| `POST /update-requests/{id}/cancel` | requester or `edit` | `{ version }` |
| `POST /update-requests/{id}/fulfil` | `edit` | `{ version }` |
| `GET /{crewId}/renewal` | `medical-requests.create` | What Request Renewal fills in: `{ crew, purposeId?, recordId? }` |
| `GET /wizard-options` | `edit`, `view-clinical` | Purposes, coverage, certificate types with their rules, clinics, document types |
| `GET /crew-search?q=` | `edit`, `view-clinical` | The existing crew lookup needs `medical-requests.create`, which a records officer may not have |
| `GET /linkable-requests?crewId=&q=` | `edit`, `view-clinical` | Finalized requests of the crew member that the user may open |
| `POST /drafts` | `edit`, `view-clinical` | `{ mode: "create" \| "update" \| "certificates", crewId, entryId? }`. Opens the author's existing draft for that crew member and mode, if there is one |
| `GET /drafts/{draftId}` | author | |
| `PATCH /drafts/{draftId}` | author | `{ step, version, values, complete? }`; one step's fields, whole. `complete: false` is Save as Draft |
| `DELETE /drafts/{draftId}` | author | Also removes its files |
| `POST /drafts/{draftId}/certificates` | author | Multipart: an optional file and the certificate's fields |
| `PATCH`, `DELETE /drafts/{draftId}/certificates/{id}` | author | |
| `POST /drafts/{draftId}/attachments`, `DELETE …/{id}` | author | |
| `POST /drafts/{draftId}/validate` | author | `{ result, checks: [{ rule, level, messageKey, params }], completeness, compliance, readiness }` |
| `POST /drafts/{draftId}/create` | author | `{ version, confirmed, notes?, fulfilUpdateRequestId? }` → `{ entryId, recordNumber, crewId, createdAt }` |

`POST /api/medical-requests/drafts` also accepts `renewsRecordId` (C-3). It is read on the first save only, and needs `crew-records.view`.

"Author" also means still holding `edit` and `view-clinical`.

**409 codes:** `update-request-closed`, `stale-version`, `stale-record`, `record-exists`, `validation-failed`, `update-request-open`, `idempotency-key-reused`. **400:** `export-too-large` and field errors.

**A list row**

```json
{
  "crewId": 8, "employeeNumber": "CRW-00815", "name": "Aquino, Alvin", "rank": "Oiler",
  "vessel": { "id": 3, "name": "MV Coral Horizon", "assignment": "onboard" },
  "medicalStatus": "fit-to-work", "nextExpiry": "2027-01-15",
  "compliance": "action-required", "readiness": "ready-for-onboarding", "updateRequested": false
}
```

**Access events:** `crew-records.listed`, `crew-record.viewed`, `crew-record.clinical-viewed`, `crew-record.file-viewed`, `crew-record.file-downloaded`, `crew-records.exported`, `crew-records.report-exported`, `crew-record.refused`.

**Browser addresses:** `/crew-medical-records`, `/crew-medical-records/new`, `/crew-medical-records/new?draft={id}`, `/crew-medical-records/{crewId}?tab=` ([section 21](#21-full-crew-record-what-is-built)).

## 5. How the modules use this

| Module | Builds |
|---|---|
| A1 | Models, requirement and compliance rules, validation, record number, supersede, finalize integration, update request commands, field access. C-1 comes first, as its own commit |
| A2 | Tables, seeds, backfill, list, basic dashboard, preview, update requests, permissions, C-2, C-4, C-5 |
| B1 | Trends, bars, insights, preview tabs, exports, summary |
| B2 | The hub, C-6. Create Medical Record, Update Record, Upload Certificate and Request Renewal stay disabled until Part C |
| C1 | Drafts, certificates, attachments, validation, create |
| C2 | The wizard, the success dialog, C-3 |
| D | Full checks, the browser walkthrough, this document's final state |

**For trying it out:** nearly everyone starts with no record (finding 9). A2 adds a development-only command, `--seed-demo-crew-records`, with fictional records, so that the hub can be checked against a hand count. It runs only when you say so.

## 6. Questions for approval

Approved 2026-12-29, each with its recommendation. Q13 was decided at the end of Part A: the Medical Officer gets all three.

| # | Question | Recommendation | Reason |
|---|---|---|---|
| Q1 | Fix the restriction text in the audit log first (C-1)? | **Yes** | It is health data in a log, against our own decision R13, and small to fix |
| Q2 | Should finalizing write the medical record, in one transaction (C-2)? | **Yes** | Otherwise every finished exam must be typed again, and the hub is wrong until someone does |
| Q3 | Keep writing `CrewMedicalClearances` as well? | **Yes** | The request's behaviour stays untouched, and it can't drift because finalized requests are closed |
| Q4 | Number records `CMR-2026-000123` instead of `MR-…`? | **Yes** | `MR-2026-…` already means a medical request draft |
| Q5 | Drop nationality, gender, civil status, employer, contract period and photo, and leave out date of birth for now? | **Yes** | No table has them, and only date of birth has a medical use. Collecting less is what the Data Privacy Act asks for |
| Q6 | Use the critical flag, the seeded matrix, and the rule that Unfit ends an earlier clearance? | **Yes**, marked for review | The flag keeps the task's three results from overlapping, and the Unfit rule keeps the clearance count honest. Business and the medical officer decide the real list |
| Q7 | Should an expired certificate warn instead of fail? | **Yes** | Old certificates belong in a history, and compliance still shows Expired |
| Q8 | Should "Unfit" be visible without clinical access? | **Yes**, without a reason | The task's table needs it, and planners must not deploy that person. The Data Protection Officer should confirm |
| Q9 | Should every wizard mode need both `edit` and `view-clinical`? | **Yes** | One simple rule. It can be loosened later; taking access away is harder |
| Q10 | Renew with the record's own purpose, without a new request purpose? | **Yes** | A new purpose would have no package and no required final documents |
| Q11 | Leave out HEIC, OCR and server-made PDFs? | **Yes** | Each needs a new package or service |
| Q12 | Approve C-3 to C-6? | **Yes** | Request Renewal, the update notices, the record number and the menu need them. Nothing changes for current users |
| Q13 | Decide the grants for the three new permissions at the end of Part A? | **Yes** | You can see exactly what each level shows first. Until then only the Administrator has them |

## 7. What is built

### Module A1: domain and application

**C-1, on its own:** `RestrictionSummary` is masked in the change history, for requests and their results history. A database test checks both.

| Where | What |
|---|---|
| `Domain/CrewRecords` | The models of decision 1, `RecordNumber` (`CMR-…`), and their rules: a draft becomes active once, an active entry only ever becomes superseded, a certificate is replaced or withdrawn |
| `StandardCrewRecords` | The certificate types, matrix, update reasons and 95% target, marked `TODO(product-review)` |
| `CertificateRequirements`, `CrewCompliance` | The matrix; certificate statuses, compliance, readiness, the profile's stored facts |
| `RecordFiling`, `FinalizedRecords` | Filing certificates; what a finalized request writes, with its duplicates |
| `RecordValidator` | The eight rules of decision 7 and completeness |
| `CertificateLineView`, `ClinicalTabView` | What each access level reads |
| `RecordUpdateService` | Ask for an update, cancel, fulfil. Its database side is in A2 |

A2 connects this code to the database and the API.

**Details settled while building**

- **An Unfit exam ends a Fit-to-Work Clearance decided on or before its own day.** What counts is the day of the clearance's exam, not the later day the results were released. A second exam on the same day can give a new clearance, but the crew member's status stays Unfit until the Unfit record is corrected or a later exam clears them. An old Unfit exam that is entered late doesn't end a newer clearance.
- **A certificate issued earlier than the current one of its type goes straight to the history**, unless the user is correcting the current one.
- **Not Cleared is stored as Unfit even when the request's result was Fit with Restrictions.** The request allows that pair. The restriction text is kept.
- **A certificate with a problem gives nothing away without clinical access.** If its type is required, the line is identical to having no certificate. If not, there is no line at all.
- **Conditions gained two inputs**, rank and crew assignment. They are unknown for a request's documents, so those work as before.
- **Coverage counts as filed** through the exam details, a certificate, or a file. A file's document type decides its item unless the author chooses one.

### Module A2: database and API

| Where | What |
|---|---|
| Migration `CrewMedicalRecords`, `docs/operations/sql/crew-medical-records.sql` | Eight tables with their indexes and checks, each client's certificate types, matrix and update reasons, C-4 and C-5. No grants: the role sync adds the Medical Officer's three when the API next starts (`--migrate` alone doesn't). The script can be run twice |
| `CrewProfiles` | Locks a crew member's profile and works it out again |
| `FinalizedRecordWriter` | C-2: Finalize & Release and the backfill write a record with the same code |
| `CrewRecordMaintenance` | The backfill, then every profile. Runs after `--migrate`, at every start, and as `--rebuild-crew-profiles` |
| `CrewRecordStore`, `CrewRecordQueryService` | The list, filters, tiles and preview |
| `RecordUpdateStore` | Request Record Update, its outbox event and notice |
| `CrewMedicalRecordsController` | `GET /`, `/filters`, `/dashboard`, `/{crewId}/preview`, `/update-request-options`; `POST` create, cancel and fulfil |
| The bell | Shows a notice about a crew record with the crew ID. It opens that crew member's preview on the hub |
| `--seed-demo-crew-records` | Development only: fictional records for the demo client, chosen by crew id |

**Details settled while building**

- **The migration makes the tables and lookups; the program writes the older requests' records.** The rules for certificates and duplicates then exist once, not again in SQL. A request whose record can't be written is logged by its id, skipped, and tried again at the next start.
- **Everyone who changes a crew member's records locks the profile first**, so two people finalizing or asking at once can't work from the same earlier state. Finalizing takes this lock before it reads the earlier `CrewMedicalClearances` row too. Before, two requests of one crew member finalized at the same moment could end in a server error for the second.
- **A crew member without a profile yet** reads as No Record and Non-Compliant.
- **A filter can't reveal a problem certificate.** It never matches the Certificate or Expiry filter, for any viewer.
- **The tiles count with the filters they open**, so a tile and its list always agree.
- **The profile itself isn't in the change history:** it repeats what its records already log, and it would show the medical status that is masked there.
- **A change of vessel, rank or matrix reaches a profile at its next recalculation**: the next change to that person's records, the next start, or `--rebuild-crew-profiles`. The app has no screen that changes them yet; one that does must recalculate too.

### Module B1: figures, tabs, exports

| Where | What |
|---|---|
| `CrewRecordTimeline` | What the records said on a day: pure code, for the trends, bars and renewal gap |
| `CrewRecordDashboard` | The range, tiles, donut, bars and insights |
| `CrewRecordExport`, `ComplianceReport` | The two CSV files |
| `CrewRecordStore` | Reads for all of these, the Examinations and Attachments tabs, and where a file is kept |
| `CrewMedicalRecordsController` | `/dashboard` with a range, the two tabs, both `content` addresses, `/export.csv`, `/compliance-report` |

**Details settled while building**

- **The tiles, donut and bars are always as of today**, so they agree with the list. The range only moves the trends and the renewal gap. Total Crew has no trend of its own; "with a record" has one.
- **What counted on a past day:** a certificate counts from its issue date until its renewal's issue date. A clearance ended by an Unfit exam counts until that exam's day, any other withdrawn one until the day it was withdrawn, and one entered in error never. Records entered late therefore change past figures.
- **A renewal** is a later-issued certificate that replaced one with an expiry date. A correction isn't one. Expired yesterday and renewed today is a gap of 1 day.
- **Insights are codes with numbers;** the browser has their text.
- **Opening a file** is logged with its id, before anything is read from storage. Files of drafts and removed files answer 404.
- **An export's access entry names the filters used, never their values.** Beside the crew ids, "status: unfit" would tell a medical status.
- **A crew member with several certificates of one type** (Other Certificate) shows the one valid longest in the export.
- **The report has the figures of both days, but no "change" column.** The protection against formulas would put an apostrophe before every negative number.

### Module B2: the hub

| Where (`frontend/src/`) | What |
|---|---|
| `features/crew-medical-records/hub/` | The page: tiles, donut, bars, insights, filters, table, preview panel, Quick Access, Request Record Update |
| `features/crew-medical-records/services/` | One service per part of the API, and `recordsMocks.ts` for tests |
| `components/data/HorizontalBarList.tsx` | New shared component: labelled bars, with their figures as text |
| `components/feedback/RestrictedPlaceholder.tsx` | New shared component: stands where details the viewer may not read would be |
| `layouts/navigation.ts`, `routes/appRoute.ts`, `App.tsx` | C-6: the four menu items. All Records opens the hub; the others and `/crew-medical-records/{crewId}` say "not built yet" |

**Details settled while building**

- **The address holds** the filters, sort, page, trend period and open preview, so a link or a reload shows the same screen. That includes a searched name, in the page's address and in the API call. The API doesn't log addresses with their query, but a web server, proxy or CDN in front of it may: hosting must leave query strings out of access logs.
- **A tile replaces the filters** instead of adding to them, so the table shows the tile's own number. A click on Total Crew Records clears them.
- **Compliance is also a filter.** The spec's four filters can't show the crew behind the donut or the "non-compliant" insight.
- **What the viewer may read follows the server's answer**, not a permission read in the browser.
- **Request Record Update and Generate Medical Summary** act on the open preview, or else on the only selected row. Without either, the buttons say that a crew member must be chosen.
- **Generate Medical Summary has its own page** since Module C2.
- **Request Renewal** came with C-3 in module C2.

### Module C1: the wizard's backend

| Where | What |
|---|---|
| `RecordDraftRules` | What each step and the certificate form accept, the validation of the whole draft, and what creating it changes: pure code |
| `RecordDraftService` | The commands: each one transaction, by the draft's author only |
| `RecordDraftStore` | The database work: locks, reads, the finalized requests that can be linked |
| `CrewRecordDraftsController` | The wizard's endpoints of section 4 |
| Migration `CrewRecordDrafts`, `docs/operations/sql/crew-record-drafts.sql` | `CrewCertificateWithdrawals`, `MedicalRecordEntries.StartVesselId`, `CrewCertificates.ReplacesCertificateId`, and one draft per author, crew member and mode. Changes no existing row. The script can be run twice |

**Details settled while building**

- **One draft per author, crew member and mode.** Starting again opens it. Starting therefore needs no `Idempotency-Key`; neither does adding a certificate (the same one twice, without a file, is added once) or a file (the same content twice answers `file-duplicate`). Only `create` needs the key.
- **Every change answers the whole draft with its new version.** That version covers the draft's certificates and files, so a record is only created as its author last saw it.
- **Save as Draft** accepts empty required fields. The validation then fails with `completeness.step-unfinished` and names the step.
- **A linked request fills in** the exam date, clinic, outcome, restrictions, and whether the exam decides the medical status. Whatever is sent for them is ignored.
- **Linking is rarely needed when creating.** Finalizing already writes the record, so linking that request answers `record-exists` with its number, and Update Record is the way. It keeps the link, and the request itself never changes.
- **Updating a request's record starts without coverage**, because a finalized request doesn't say what it covers. The author chooses it. The earlier versions' files and the certificates that are kept count as filed.
- **A replaced certificate is chosen, not guessed.** `replacesCertificateId` also corrects an issue date backwards.
- **An expiry date later than the policy allows** is accepted by the form and fails the validation, which names the latest date.
- **The certificate's issuer is required; its number isn't.** Without a number, the validation warns that a duplicate can't be ruled out.
- **A stale update can't be rescued:** once another record took the base's place, `validate` and `create` answer `stale-record`, and the author discards the draft.
- **`validate` saves nothing.** It works out the compliance and readiness by creating the record in memory.
- **Access log:** opening a draft and listing linkable requests are `crew-record.clinical-viewed` with the draft's id or a count. Someone else's draft answers 404 and is logged as `crew-record.refused`. Changes are in the change history, with clinical fields masked.
- **Files of a draft can't be opened** before the record is created. Discarding a draft deletes its rows and files.

### Module C2: the wizard

| Where | What |
|---|---|
| `features/crew-medical-records/create/` | The page: `CreateMedicalRecordWizard`, the five `steps/`, `RecordCreatedDialog`, `useRecordWizard` (the draft) and `recordForm.ts` (the forms' rules, pure code) |
| `features/crew-medical-records/services/` | `recordDrafts`, `certificates`, `recordValidation`, `recordRenewal`, and `wizardMocks.ts` for tests |
| `features/crew-medical-records/i18n/create.en.ts` | The wizard's texts, and one for every message of the validation |
| `routes/appRoute.ts`, `App.tsx` | `/crew-medical-records/new`: `?draft=` reopens a draft; `?mode=`, `crew=` and `entry=` start one |
| Hub | Create Medical Record, Upload Certificate, Update Record and Request Renewal work |
| C-3, backend | `RecordRenewals`, `GET /{crewId}/renewal`, `renewsRecordId` on a request draft, table `MedicalRequestRenewals` (migration of that name, `docs/operations/sql/medical-request-renewals.sql`; it can be run twice) |
| C-3, request wizard | `/?renew={crewId}` fills in the crew member and purpose and shows a notice. Without it the wizard opens and saves as before |

**Details settled while building**

- **Choosing a crew member starts the draft.** From then on its id is in the address, so a reload continues it. Choosing someone else keeps the draft, unless nothing was entered.
- **Moving on saves; going back doesn't.** Moving on saves every changed step and refuses missing fields. Certificates, files and "None to declare" are saved at once.
- **Step 5's notes, answer and confirmation are not part of the draft.** Leaving with typed notes asks first.
- **A started certificate stops Next** until it is added or cleared, so it can't be forgotten.
- **Required Certificates** reads the certificates tab of the crew member's preview, so opening Step 3 writes one more access entry.
- **A file is uploaded with its document type**, which decides its sensitivity, so the type is chosen first. A file chosen for a certificate can be viewed before it is sent, without leaving the computer.
- **The open update request must be answered** with Yes or No before the record can be created.
- **Creating is safe to repeat.** The same key is sent until the server answers, so a lost answer can't create a second record.
- **Go to Crew Medical Records** filters the table by the new record's Crew ID, because the row could be on any page.
- **A renewal's purpose is PEME or Periodic.** A record made for anything else, such as Post-Illness, is renewed as Periodic, so the request doesn't reveal why the earlier record was made.
- **Creating and updating need `view-clinical` as well as `edit`** in the browser too, as the API asks. With `edit` alone, only closing update requests is offered.
- **Two shared parts got optional additions:** `ApiProblem.existingRecord`, and `describe` and `empty` on `ImpactChecklist`. Their other uses are unchanged.
- **Tests in `*.test.tsx` files now run.** Vitest only collected `*.test.ts`, so the hub's component tests of module B2 had never run. Running them showed one defect, now fixed: screen readers heard a text key where a trend had not changed.
- **A certificate the validation would refuse for its dates says "Problem found"** in the wizard's list. The browser check showed one with an expiry later than the policy allows as "Valid".

## 8. Verification (Part D)

Checked 2026-12-29 and 2026-12-30. "Browser" means the running application, signed in as a Medical Officer with test records. "Tests" means the automated tests, which for the database use a real PostgreSQL.

| Check | Result | How |
|---|---|---|
| Create, update and upload; number assigned; the success dialog | Works | Browser |
| An expiry beyond the policy, or the same number twice | Refused | Browser |
| A certificate with overlapping dates and no number | Warned, can go on | Browser |
| An update keeps the history | All four versions are listed, each with what replaced it | Browser |
| A certificate that expires within 30 days | Expiring; the crew member is Action Required; the tile counts them | Browser |
| An expired certificate | Expired; Non-Compliant; the tile drops them | Browser |
| Request Record Update, then closed from the wizard | The wizard asks Yes or No, and Yes closes it | Browser |
| Pending Updates counts an open request | Works | Tests; the browser still showed the figure cached for 60 seconds |
| Request Renewal | The request wizard opens filled in, and the link is saved | Browser |
| The exam of a finalized request entered again, linked or by hand | Refused, naming the record that exists | Browser |
| Export and compliance report | Status level only; the report has no names | Browser and tests |
| Formulas in exports, and the access log of every read | Escaped; logged | Tests |
| A status-only user | No clinical field in any answer; can't create | Tests. No role has only this level |
| Another company's data | Not found | Tests |
| Finalizing a request writes the record and its two certificates; the crew member becomes Compliant | Works | Browser, from check-in to finalize |
| The record is written once, or nothing is | Works | Tests |

**The tiles can be up to 60 seconds behind** a change (decision 10). The table and the preview are always current.

### Needs review before go-live

| Who | What |
|---|---|
| Business and medical | The certificate types, the requirements matrix and the validity months (decision 3), the 30 days and the 95% target, the dashboard's definitions (decision 10) |
| Data Protection Officer | The personal fields left out (decision 4), how long records and abandoned drafts are kept, encryption at rest, "Unfit" being visible at status level |

### Left for later

- `TODO(ocr)`: certificates are typed in; nothing reads the files.
- `TODO(pdf)` is done for the medical summary (Module C1).
- `TODO(photo)`: initials until the crew data has photos.
- The Medical History page is a placeholder. View Full Record is built: [section 21](#21-full-crew-record-what-is-built). Certificates & Clearances opens PEME & Certificates for who may see it, and Record Requests has [its own document](record-requests.md).
- Expiry reminders: expiry is worked out when read, and nobody is told.

## 9. Quick Access actions: Module 0

**Status:** approved 2026-12-31, all recommendations included. [Section 14](#14-quick-access-actions-what-is-built) says what is built.

Four actions, in four parts with a review after each: A Upload Certificate, B record updates, C medical summary, D deployment clearance.

### 9.1 Prerequisites

| The task asks for | What the repository has | Result |
|---|---|---|
| Records hub, wizard, compliance, validation, supersede, finalize integration | Built (section 7) | Reused |
| Attachments, access log, change history, outbox, in-app notifications | Built; notices can already be about a crew record (C-4) | Reused |
| **Approval engine** | Built, but **every approval belongs to a medical request**: `ApprovalInstances` requires a request and a change request | Its rules are reused. Its table needs C-8 |
| **PDF decision** | Postponed; no library was approved | Decision E5 |
| `KeyValueCard`, `ImpactChecklist`, `FormDialog`, `HorizontalWorkflowTracker`, `StatusChecklist`, `ApprovalProgress` | Exist | Reused |
| `FilePreviewModal`, `DataTableCard`, `ChangeSummaryTable` | `FilePreviewDialog` exists; there is no table card; `ChangesTable` exists for request edits only | The first is reused. The last two are built, small |
| `AGENTS.md`, Level 3 evaluator, module availability check | Don't exist | As in section 1.1: this folder's documents and `[RequirePermission]` |

### 9.2 Findings that shape the decisions

1. **Upload Certificate already works**, as the wizard's `certificates` mode: a certificate-only record (`CertificateFiling`) with drafts, validation and its own number. Part A is mostly a new screen.
2. **"Request Record Update" already means something else:** asking a colleague to update a record, with a reason from a list (decision 11). It carries no new values.
3. **Only the Medical Officer (and the Administrator) can open crew records.** There is no Records Officer role, and HR has no access.
4. **Nobody approves their own request, so approvals need two Medical Officers.** With one, every record update and clearance that needs approval waits forever.
5. **Users have no title and no signature.** Both are asked for on the clearance document.
6. **`CrewDeployments` holds only** vessel, position, joining date and status. Deployment type, period and requestor have no source.
7. **"Planning & Deployment" is a text on the company**, not a team with members. A notice needs people.
8. **The profile isn't in the change history** (section 7, A2), so a next review date stored there would leave no trace.
9. **Test results per procedure** (vision, hearing and so on) exist only for exams that came from a medical request.
10. **PDFsharp/MigraDoc is no longer MIT.** Version 6.5.0 and later are AGPL-3.0 or commercial. 6.2.4 is the last MIT version, and it supports .NET 10. An earlier document called the library MIT without this limit.

## 10. Quick Access actions: decisions

### E1: what Upload Certificate does

**A small record entry of its own, as today.** It gets a `CMR` number, and the current exam entry never changes. Attaching to the active entry would break the rule that an active entry never changes.

- The dialog uses the existing draft endpoints with `mode: "certificates"`. **No second set of endpoints**: the task's `certificate-uploads` would do the same work twice.
- One certificate per upload, with "Add another" at the end. An older draft with several certificates still opens in the wizard.
- **Results:** Problem found when a check fails; Valid with warnings when one warns; otherwise Valid. Problem found can't be completed.
- **An already expired certificate is a warning**, as approved in Q7. It is filed as history, and compliance shows Expired.
- The company check reads "Checked against company requirements".
- `crew-records.upload-certificate` opens this mode without `edit`. It still needs `view-clinical`, because the certificate's number and issuer are clinical.

### E2: record updates

**A new `RecordUpdate`, beside the existing request.** The two do different jobs:

| | Request Record Update (exists) | Record update (new) |
|---|---|---|
| Says | "Please update this record" | "Change these values" |
| Holds | Reason, due date, assignee | The change, documents, priority, approval |
| Needs | `request-update` | `request-update` and `view-clinical` |

- **With clinical access, Quick Access opens the new flow. Without it, the existing dialog stays**, because the new flow shows the current clinical values.
- An applied update can close an open request, as the wizard already does.
- **The change is prepared as a draft entry**, so the wizard's validation, files, supersede and numbering code does the work. The before and after values are stored when it is submitted.

| Update type | Certificate | Exam entry |
|---|---|---|
| Update existing record | A newer certificate replaces it | Not offered: a new exam is a new record |
| Add new record | A certificate is added | Opens Create Medical Record |
| Correct details | The corrected certificate replaces it | A corrected version supersedes it |
| Mark as superseded | Withdrawn, with a reason from the existing list | Not offered |

- "Mark as superseded" is labelled **"No longer in use"**: in this module, superseded means that something took its place.
- **Remarks** are stored as the entry's notes.
- **Fit-to-work result, restrictions and exam date** can only be changed on an exam entry.

**When it is applied straight away:** the user holds `apply-update`, and the fitness outcome, restrictions and exam date don't change. Otherwise it goes for approval.

**Approval:** one step, the Medical Officer role, 16 working hours, marked for review. No new Records Officer role.

**States:** Draft → Pending Approval → Applied, or Rejected, or Withdrawn. Applying straight away goes from Draft to Applied.

- One pending update per record, so two people can't change the same one.
- **Approving checks everything again.** If the record changed meanwhile, the answer is 409 `stale-record`; the approver can only reject.
- A rejection leaves the record as it was. The rejected update stays readable, and a new one can start from it.
- **Requested Effective Date is labelled "Needed by".** A change takes effect when it is applied: nothing runs on a schedule, so a future date would promise something the system doesn't do.
- **Documents:** the matrix lists certificate types, not documents per change. A short rule list is seeded for review: the certificate's file for a new, renewed or corrected certificate; the Fit-to-Work assessment or PEME report for a changed outcome; otherwise optional.
- **Honest status:** a document reads "Verified by {name}" once an approver approved the update. After a direct change it reads "Not separately verified".
- **Pending Updates** counts crew with an open request or a pending update, once each.

### E3: non-medical certificates

**Left out.** The six certificate types are all medical, and no crewing or training system is connected. The form says so beside "Other Certificate". The requirements matrix covers medical types only.

### E4: medical summaries

| Section | `view` | + `view-clinical` |
|---|:-:|:-:|
| Personal Info: crew ID, name, rank, vessel | ✓ | ✓ |
| Fit-to-Work Status: status, readiness, validity | ✓ | ✓ |
| Certificates & Clearances: type, status, dates | ✓ | ✓, with issuer and number |
| Immunization Records: status and dates | ✓ | ✓, with issuer and number |
| Compliance Notes; Insights | ✓ | ✓, with restrictions |
| Medical History; PEME / Exams | Locked | ✓ |
| Attachments: document types and dates, never file names | Locked | ✓ |
| Key assessments; restrictions; medical recommendation | Left out | ✓ |

- **A snapshot is stored data**, with its number, code, time and the versions it was made from. It never changes.
- **Who reads it decides what is shown.** A summary made with clinical access and shared with a status-level user shows that user the status level only. Clinical sections are stored apart.
- **Key assessments** come from the medical request's procedures. A hand-entered exam shows "Not recorded".
- **Insights are rules.** "No critical findings" becomes "No Unfit or restricted outcome in this period", which is what the data can show. Status-level users don't get that line.
- **Sharing** offers active users with `crew-records.view`. Today that is the Medical Officers and the Administrator. A share gives no access: the reader's own permissions are checked every time.
- Snapshots are health data: encryption at rest and a retention period are still open ([P0-5](production-readiness-review.md)).

### E5: PDF files

| | Licence | Notes |
|---|---|---|
| **PDFsharp-MigraDoc 6.2.4** | **MIT**, any use | Supports .NET 10. The last MIT version: later ones are AGPL-3.0 or commercial |
| PDFsharp-MigraDoc 6.5 and later | AGPL-3.0 or commercial | AGPL would oblige us to publish the application's source, or to buy a licence |
| QuestPDF | Community: free below USD 1M yearly revenue; not for listed or public-sector companies | Paid above that. Ships native files |
| No library | | Print view only, `TODO(pdf)` |

**Recommended: PDFsharp-MigraDoc, fixed at exactly 6.2.4.**

- A test fails the build if the version changes, so nobody updates into the AGPL by accident.
- **The risk:** 6.2 may get no more security fixes. It is small here, because we only write PDFs from our own data and never open someone else's file with it.
- It also needs **one font file in the repository** (Noto Sans, SIL Open Font Licence), because the server image has no fonts.
- Licences were read from the packages on nuget.org on 2026-12-31. For a legal opinion, ask your lawyer.

Files are made once, stored with their hash and served as stored. A summary has a status-level file, and a clinical one when it was made with clinical access.

### E6: deployment clearances

**Source:** the crew record's compliance. A medical request only opens the form.

**Ready means:** the medical status is Fit to Work or Fit with Restrictions, and every required certificate is Valid or Expiring. A missing or expired one blocks, critical or not. "To be confirmed" is shown and doesn't block.

**States:** Draft → Pending Approval → Approved → Issued → Revoked; or Rejected, or Withdrawn before it is issued. Expired is worked out on read.

- **Valid until** is never later than the earliest expiry of the required certificates, nor than 12 months after Valid from (a company setting, marked for review). It warns when it ends before the deployment does.
- **The checks run again** when it is submitted, approved and issued.
- **Restrictions** are required for Fit with Restrictions. They show on screen with clinical access. **The document says only "Cleared with restrictions"**, because it leaves the app's control.
- **An issued clearance stops being valid when the crew member stops being ready**, for example after an Unfit exam. The verification page then says it is not valid any more, without the reason, which is about the crew member's health. It is worked out on read, so finalizing a request doesn't change.
- **Reissuing** makes a new clearance and revokes the old one, with the reason `reissued`. One draft or pending clearance per crew member.

**The approver** is the chosen user, who needs `approve-clearance`, `view-clinical` and a title, and isn't the requester. If they leave or lose access, the requester withdraws and chooses someone else.

**Signature: typed only.** "Approved electronically by {name}, {title} on {time}". **Signature images are left out:** an image proves nothing that the approval record doesn't, and it can be copied from any PDF. Adding them later would need upload, storage and removal of personal data that nothing else needs.

**Titles** are set by an administrator in Users & Roles, not by the user. The document keeps the name and title as they were at approval.

**Verification:** an internal page that takes the number and code.

- It answers Valid, Expired, Revoked, or Not valid, with the crew ID, name, vessel and dates. Never a reason or restriction.
- A wrong code and an unknown number get the same answer. Attempts are limited per user and logged.
- The code is 16 random characters, about 80 bits.
- **The code is sent in the request's body, not in the address** (the task has `GET …?number=&code=`), because addresses end up in logs and browser history.
- It also checks summaries, which carry a code too.

### E7: medical requests and clearances

- **A finalized request with the outcome Cleared offers "Create Deployment Clearance"**, prefilled with the crew member, to users who may create one.
- **"Ready for Onboarding" stays beside it.** Finalizing doesn't change. The handoff says the medical work is done; the clearance is the signed document. Replacing it would stop deployments until every step has two officers.

### E8: templates and next review

- **Templates** belong to one user: name, type, sections, format. At most 20. A section the user may no longer read is left out when the template is used.
- **Next review** gets its own table, `CrewMedicalReviews`, so its changes are in the change history (finding 8). It needs `edit`.
- "Review due" shows from that date on, in the list and as a filter. It is a separate mark and **doesn't change compliance or readiness**. It stays until someone sets a new date or clears it.

### E9: numbers

`MRU-2026-000123`, `MSU-2026-000123` and `DCL-2026-000123`: **six digits, like every other number**, not the task's five. They use the existing counter. A record update gets its number when submitted, a summary when generated, a clearance when issued.

### E10: permissions

| Task name | Code | Proposed for |
|---|---|---|
| UploadCertificate | `crew-records.upload-certificate` | Medical Officer (granted 2026-12-31) |
| ApplyRecordUpdate | `crew-records.apply-update` | Medical Officer: **not granted**. Their updates go to a second officer |
| GenerateMedicalSummary | `crew-records.generate-summary` | Medical Officer (granted 2026-12-31) |
| ShareMedicalSummary | `crew-records.share-summary` | Medical Officer (granted 2026-12-31) |
| CreateDeploymentClearance | `crew-records.create-clearance` | Medical Officer (granted 2026-12-31) |
| ApproveDeploymentClearance | `crew-records.approve-clearance` | Medical Officer (granted 2026-12-31) |
| RevokeDeploymentClearance | `crew-records.revoke-clearance` | Medical Officer (granted 2026-12-31) |
| VerifyClearance | `crew-records.verify-clearance` | Medical Officer, Crewing Officer, Manning Manager, Operations Head (granted 2026-12-31) |

- **Ten of the 11 proposed grants are made.** `apply-update` stays with the Administrator, because it skips the second officer. A company can give it to a role.
- All but `verify-clearance` also need `crew-records.view`. Creating a clearance also needs `view-clinical`, because of the restrictions.
- `verify-clearance` alone opens the verification page and nothing else.
- The task lets the approver revoke as well. One permission decides it: `revoke-clearance`.
- **HR gets nothing**, as today. The status level is checked by tests; no role has only that level.

**Notify Planning & Deployment** tells every active user with `verify-clearance`, except the sender. The notice has the clearance number and crew ID, and opens the verification result. The outbox event carries ids only.

## 11. Quick Access actions: changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| C-7 | Upload Certificate opens the new dialog instead of the wizard | Part A |
| C-8 | `ApprovalInstances` can belong to a record update or a clearance: request and change request may be empty, and a check requires exactly one subject. Two action types are added. Existing approvals and their screens don't change | The engine only knows medical requests |
| C-9 | Approvals gets a fourth view, **Crew records**, for these approvals. The existing three don't change. It shows only to users who have something to decide there or may approve | Mixing them into the request queue would change its rows, filters and bulk actions |
| C-10 | With clinical access, Request Record Update and Update Record open the new flow. The wizard's update mode stays for its open drafts | Part B |
| C-11 | Pending Updates also counts updates waiting for approval; the hub gets the "Review due" mark and filter | Part B |
| C-12 | Generate Medical Summary opens the new page and needs `generate-summary` instead of `export`. The print-only summary and `GET /{crewId}/summary` are removed | Part C |
| C-13 | Users get a title, edited in Users & Roles | E6 |
| C-14 | A finalized, cleared request shows Create Deployment Clearance | E7 |
| C-15 | `RequestNumberCounters` accepts `MRU`, `MSU` and `DCL` | E9 |

## 12. Quick Access actions: contract

Base address `/api/crew-medical-records`, with the rules of section 4: `crew-records.view` everywhere except verification, `Idempotency-Key` on commands that create something, a `version` on changes, another company's data answers 404.

**Part A** adds no endpoint. `POST /drafts` with `mode: "certificates"`, and that draft's own endpoints, also accept `upload-certificate` instead of `edit`.

| Task | Here |
|---|---|
| `POST …/{crewId}/certificate-uploads` | `POST /drafts` and `POST /drafts/{id}/certificates` |
| `PATCH …/{uploadId}` | `PATCH /drafts/{id}/certificates/{certificateId}` |
| `POST …/validate`, `…/complete` | `POST /drafts/{id}/validate`, `…/create` |

**Part B**

| Endpoint | Also needs | Notes |
|---|---|---|
| `GET /{crewId}/record-updates/options` | `request-update`, `view-clinical` | The records that can be changed, types, reasons, document rules, deployments |
| `POST /{crewId}/record-updates` | same | `{ type, certificateId? \| entryId?, reasonCode }`; opens the author's own draft if there is one |
| `GET /record-updates/{id}` | author, approver or `edit`; with `view-clinical` | Values, changes, documents, checks, approval |
| `PATCH /record-updates/{id}` | author | `{ step, version, values }` |
| `POST`, `DELETE /record-updates/{id}/documents` | author | The upload rules of section 4 |
| `POST /record-updates/{id}/validate` | author | Saves nothing |
| `POST /record-updates/{id}/submit` | author | `{ version, confirmed }` → `{ number, status: "applied" \| "pending-approval" }` |
| `POST /record-updates/{id}/withdraw` | author | Before the decision |
| `POST /record-updates/{id}/approve`, `…/reject` | the step's approver | Reject needs a reason code |
| `PUT /{crewId}/next-review` | `edit` | `{ date \| null, version }` |

**Part C**

| Endpoint | Also needs | Notes |
|---|---|---|
| `POST /{crewId}/summaries/preview` | `generate-summary` | Saves nothing; the access is logged |
| `POST /{crewId}/summaries` | `generate-summary` | `{ type, from, to, sections, notes? }` → id and number |
| `GET /summaries/{id}` | | Shown at the reader's own access level |
| `GET /summaries/{id}.pdf` | `generate-summary`, or shared with the user | Logged before it is sent |
| `GET /summaries/{id}/share-options`, `POST /summaries/{id}/share` | `share-summary` | `{ userIds }`, at most 20 |
| `GET`, `POST`, `DELETE /me/summary-templates` | `generate-summary` | |

**Part D**

| Endpoint | Also needs | Notes |
|---|---|---|
| `GET /{crewId}/clearance-readiness` | `create-clearance` | Status, checks, deployment, latest Valid until, possible approvers |
| `POST /{crewId}/deployment-clearances` | `create-clearance` | Draft |
| `GET`, `PATCH /deployment-clearances/{id}` | creator edits; `view` reads | |
| `POST …/{id}/submit`, `…/withdraw` | creator; a user with `revoke-clearance` may withdraw too | Submit runs every check |
| `POST …/{id}/approve`, `…/reject` | the chosen officer | |
| `POST …/{id}/issue` | creator or the officer | After approval: number, code, file |
| `POST …/{id}/revoke` | `revoke-clearance` | Reason code |
| `GET …/{id}.pdf` | `create-`, `approve-` or `revoke-clearance` | Issued ones only |
| `POST …/{id}/notify` | creator | Once per clearance |
| `GET /deployment-clearances/approvals?view=pending\|decided` | `approve-clearance` | What waits for the user, or the last 50 they decided |
| `GET /deployment-clearances/reasons` | `approve-` or `revoke-clearance` | Rejection and revocation reasons |
| `PUT /api/users/{id}/title` | `users.manage` | C-13: `{ title \| null }`, at most 100 characters |
| `POST /verify` | `verify-clearance` | `{ number, code }`; the only endpoint, with the next, that doesn't need `view` |
| `GET /deployment-clearances/{id}/verification` | `verify-clearance` | The same answer, from a notice |

**New 409 codes:** `update-pending`, `clearance-open`, `not-ready`, `valid-until-too-late`, `not-approved`, `already-issued`, `already-notified`, `not-valid`, `clearance-closed`, `approver-not-available`. **403:** `not-approver`, `not-yours`, `own-request`.

**Access events:** `record-update.viewed`, `medical-summary.previewed`, `.generated`, `.viewed`, `.downloaded`, `.shared`, `deployment-clearance.viewed`, `.issued`, `.downloaded`, `.verified`, `.verify-failed`. Changes are in the change history. Masked there: the changes' values, notes, restrictions, snapshot contents, verification codes and storage keys.

**New tables:** `RecordUpdates`, `CrewMedicalReviews` (B); `MedicalSummaries`, `MedicalSummaryShares`, `SummaryTemplates`, `CrewGeneratedDocuments` (C); `DeploymentClearances` (D).

**Browser addresses:** `/crew-medical-records/{crewId}/summary/new`, `/crew-medical-records/summaries/{id}`, `/crew-medical-records/updates/{id}`, `/crew-medical-records/{crewId}/clearance/new`, `/crew-medical-records/clearances/{id}`, `/crew-medical-records/verify`, `/medical-requests/approvals/crew-records`.

## 13. Quick Access actions: questions for approval

Approved 2026-12-31, each with its recommendation. The grants of Q26 are still decided part by part.

| # | Question | Recommendation | Reason |
|---|---|---|---|
| Q14 | Keep the certificate upload as its own small record, on the existing endpoints? | **Yes** | It is built, tested, and keeps active entries unchanged |
| Q15 | Add record updates beside the existing request, instead of replacing it? | **Yes** | One asks a colleague, the other changes values |
| Q16 | Always send fitness outcome, restrictions and exam date for approval? | **Yes** | They decide whether someone may sail; a second person should look |
| Q17 | Seed the Medical Officer as approver, without a Records Officer role? | **Yes** | No such role exists. **You need at least two Medical Officers** |
| Q18 | Leave out non-medical certificates? | **Yes** | There is no source for them |
| Q19 | Use PDFsharp-MigraDoc 6.2.4 and the Noto Sans font? | **Yes** | The only option that is free for any company size. Fixed at that version |
| Q20 | Leave out signature images? | **Yes** | The logged approval is the proof; an image can be copied |
| Q21 | Limit a clearance to 12 months? | **Yes**, marked for review | The same as the default clearance validity |
| Q22 | Show an issued clearance as not valid when the crew member is no longer ready? | **Yes** | Otherwise someone found unfit still has a valid clearance |
| Q23 | Offer the clearance on finalized requests and keep "Ready for Onboarding"? | **Yes** | Nothing existing changes |
| Q24 | Send the verification code in the body, not the address? | **Yes** | Addresses are logged |
| Q25 | Approve the changes C-7 to C-15? | **Yes** | Each part needs its own; none changes a medical request's behaviour |
| Q26 | Decide the 11 grants at the end of each part? | **Yes** | As in Q13: you see first what each one opens |

## 14. Quick Access actions: what is built

### Module A1: Upload Certificate, backend

No new endpoint, table or migration. The certificate drafts of module C1 already checked the file, validated, filed and recalculated.

| Where | What |
|---|---|
| `Permissions` | `crew-records.upload-certificate`. Only the Administrator has it, until its grant is approved |
| `RequireAnyPermission` | New attribute: one of several permissions opens an endpoint. The access log names them all when it refuses |
| `CrewRecordDraftsController`, `RecordDraftService` | A `certificates` draft accepts `upload-certificate` instead of `edit` |

**What `upload-certificate` without `edit` doesn't open**

- Creating or updating a whole record, or an older draft of one.
- `replacesCertificateId`: naming the certificate to replace corrects a record, whatever its dates. A newer certificate still takes over by itself.
- Closing an update request with the upload, and the list of finalized requests.

### Module A2: Upload Certificate, the dialog

| Where (`frontend/src/features/crew-medical-records`) | What |
|---|---|
| `actions/uploadCertificate` | The dialog: Select File, Certificate Details, Validation & Compliance, Complete |
| `create/steps/CertificateFields.tsx` | The certificate's fields, taken out of the wizard's form so both use them |
| `hub/QuickAccessBar.tsx`, `CrewMedicalRecordsPage.tsx` | The Upload Certificate button opens the dialog, for the selected crew member if there is one |
| `routes/appRoute.ts` | `/crew-medical-records/new?mode=certificates` opens the hub with the dialog. The links on PEME & Certificates use it |

The dialog uses the wizard's draft, certificate and validation services. It has no service of its own.

**Details settled while building**

- **The browser reads the file's first bytes** and says at once when it isn't a PDF, JPG or PNG. The server checks again.
- **Upload & Validate needs the file and the certificate number; Save as Draft doesn't.** In the wizard both stay optional.
- **The expiry date comes from the validity rules** until the user types another.
- **An older draft with several certificates or supporting files opens in the wizard**, which can show them all.
- **Cancel asks** when something was entered or saved in this visit. A draft with nothing in it is deleted.
- **A file that is already saved can't be previewed** until the upload is complete.
- **Fixed: another type for a saved certificate** failed with a server error, in the wizard too, because the type is part of the certificate's key. The certificate now gets a new row and keeps its file.

### Module B1: record updates, backend

In the code these are "record changes" (`RecordChange…`), because `RecordUpdate…` already names Request Record Update, which only asks somebody to update a record. Tables and addresses use the contract's names.

| Where | What |
|---|---|
| `Domain/CrewRecords/RecordUpdate.cs` | The update (`Draft` → `PendingApproval` → `Applied`, `Rejected` or `Withdrawn`), its field changes, and `CrewMedicalReview` |
| `RecordChangeRules` | The fields before and after, the documents needed, when an approval is needed, and the checks beside the wizard's |
| `RecordChangeService`, `RecordChangeStore` | The commands. New values are a draft record entry that belongs to the update; filing, replacing and recalculating are the wizard's own code |
| `CrewRecordUpdatesController` | The endpoints of section 12 |
| Migration `RecordUpdates`, `docs/operations/sql/record-updates.sql` | `RecordUpdates`, `CrewMedicalReviews`; an approval belongs to a change request or a record update, never both; the `MRU` counter. It can be run twice and taken back |
| `StandardApprovals` | The policy "Medical record update": Medical Officer, 16 working hours, marked for review. The start-up sync adds it to every client |
| `Permissions` | `crew-records.apply-update`. Only the Administrator has it, until its grant is approved |

**What each type does**

| Type | For | Needs |
|---|---|---|
| `update` | A certificate in use | A later issue date than the one it replaces, and its file |
| `add` | A new certificate | Its file |
| `correct` | A certificate or an examination | A certificate's file; for an examination, a Fit-to-Work Assessment or Medical Examination Report when the outcome changes |
| `end-use` | A certificate in use | A reason from the wizard's list; no document |

The document rules are marked `TODO(medical-review)`.

**Endpoints added to the contract**

| Endpoint | Why |
|---|---|
| `DELETE /record-updates/{id}` | Discard the author's own draft with its files |
| `GET /record-updates/{id}/documents/{documentId}/content` | An approver must be able to open what they approve. Logged before the file is sent |
| `GET /record-updates/approvals?view=pending\|decided` | The list for Approvals › Crew records. No record values |
| `fromUpdateId` on `POST /{crewId}/record-updates` | Start again from the author's own rejected or withdrawn update: the values, not the files |

**Details settled while building**

- **One draft per user and crew member.** Starting again opens it, whatever it is about. Its record entry isn't one of the wizard's drafts, so neither blocks the other.
- **An update that waits blocks another one of the same record**, whoever starts it: 409 `update-pending`.
- **The record can change meanwhile.** Then the update is stale: a draft can only be discarded, one that waits only rejected or withdrawn.
- **An approval runs every check again** and applies the update in the same transaction. The record is confirmed by the update's author; the decision is the approver's.
- **Nobody approves their own update**, so a company needs two Medical Officers.
- **A rejected or withdrawn update keeps its values and files**, readable to its author, its approvers and editors.
- **A certificate that ends before the chosen deployment starts** is a warning, not a failure.
- **Notes on these approvals are masked in the change history**, because they can be clinical. Notes on request approvals are recorded as before.
- **Pending Updates** counts a crew member once, with an open request, a waiting update or both. The list says which: `updateRequested`, `updatePending`.
- **"Review due"** is `reviewDue` on the list and the preset `review-due`. It changes neither compliance nor readiness.
- **Notices** (added with Part D): the officers who may decide are told when an update is submitted, and the requester when it is decided. They carry the `MRU` number and the crew ID only.

### Module B2: record updates, the pages

| Where | What |
|---|---|
| `actions/recordUpdate/RecordUpdateWizard.tsx` | `/crew-medical-records/updates/new?crew=…` and `/updates/{id}`: the wizard for the author's draft, the result for everybody else who may read it |
| `RequestDetailsStep`, `UpdateInformationStep`, `AttachDocumentsStep`, `ReviewSubmitStep`, `CompleteStep` | The five steps. `CompleteStep` also shows a waiting, rejected or withdrawn update, and is where an approver decides |
| `RecordApprovalsPage` | `/medical-requests/approvals/crew-records`: what waits for the user, and the last 50 they decided. Nothing is decided from the list |
| `NextReviewDialog`, `DecisionDialog` | Set or clear the next review; approve, reject or withdraw |
| `components/data/ChangeSummaryTable` | Field, current and updated value, with changed rows highlighted. Step 2 puts its inputs in the last column |
| `updateForm.ts`, `updateText.ts`, `updateProblem.ts` | The forms, checks and wording, without rendering |
| `services/recordUpdates.ts`, `recordUpdatesMocks.ts` | The API, and a stand-in for tests |

**What changed on existing pages** (C-9 to C-11)

- **Request Record Update** and **Update Record** open the new pages for users who hold `request-update` and `view-clinical`. Without clinical access, Request Record Update still asks a colleague. Without `request-update`, Update Record still opens the wizard's update mode.
- **Approvals** has a fourth view, Crew records, for users with clinical access.
- **The records list** marks "Update waiting for approval" and "Review due", and has a Review due filter. The preview shows the next review, which `edit` can change.

**Details settled while building**

- **The type and the record can't be changed once the draft exists.** To change another record, the draft is discarded.
- **Nothing is saved until the first Next or Save as Draft**, so opening the page leaves nothing behind.
- **A new examination isn't an update**: "Add new record" links to Create Medical Record.
- **The documents read** "Waits for verification", then "Verified by {officer}" after an approval, or "Not separately verified" after a direct change.
- **Print / Download Summary** prints the page. A summary document comes with Part C.
- **Records made from a finalized medical request can be corrected.** The wizard's check of what a record covers no longer applies to updates: these records cover nothing, and an update can't change that.

### Module C1: medical summaries, backend

| Where | What |
|---|---|
| `Domain/CrewRecords/MedicalSummary.cs` | The summary, its shares, its files (`CrewGeneratedDocument`), a user's templates and the verification code |
| `SummaryRules`, `SummaryContent` | What each type and section contains, at either access level, and the insights: pure code |
| `MedicalSummaryService`, `MedicalSummaryStore` | Preview, generate, read, save as PDF, share and templates |
| `Infrastructure/Documents` | `SummaryPdfWriter` with PDFsharp-MigraDoc 6.2.4, and the one font, Noto Sans Regular, with its licence |
| `MedicalSummariesController` | The endpoints of section 12 |
| Migration `MedicalSummaries`, `docs/operations/sql/medical-summaries.sql` | `MedicalSummaries`, `MedicalSummaryShares`, `SummaryTemplates`, `CrewGeneratedDocuments`; a notice can be about a summary; the `MSU` counter. It can be run twice and taken back, which loses the summaries |
| `Permissions` | `crew-records.generate-summary`, `crew-records.share-summary`. Granted to the Medical Officer on 2026-12-31 |

**Types**

| Type | Always has | Starts with also |
|---|---|---|
| `full` | Personal Info, Certificates & Clearances, Fit-to-Work Status | Every other section |
| `deployment-readiness` | Certificates & Clearances, Fit-to-Work Status | Personal Info, Immunization Records, Compliance Notes, Insights |
| `certificates` | Certificates & Clearances | Personal Info, Immunization Records, Compliance Notes, Insights |
| `medical-history` | Medical History, so it needs clinical access | Personal Info, PEME / Exams, Fit-to-Work Status, Attachments, Insights |

**Details settled while building**

- **Two contents are stored**, one per access level, each with its own PDF made at the same moment. A reader gets one or the other; nothing is filtered on the way out. A user without clinical access makes only the status-level one.
- **The database account can't change or delete a summary or its files' entries.** A file that is gone or was changed in storage isn't served: 409 `file-unavailable`.
- **A locked section is refused**, not silently left out: 400 on `sections`. A saved template does leave it out.
- **The period** limits history, examinations, attachments and what the insights say about examinations. Statuses and certificates are as of the day it was generated. At most 20 years, never in the future.
- **Notes written with clinical access** are shown only to clinical readers.
- **The medical recommendation follows from the medical status:** the records keep none of their own. `TODO(medical-review)`.
- **Left out for everybody:** internal notes, licence numbers, file names and replaced records.
- **The status-level timeline has no examination dates**, because those are clinical.
- **An empty preview** is a full summary of the last 12 months, and also says what the form can offer: the types, the sections and which are locked.
- **Insights** name what is missing, expired or due within 90 days. A certificate with a problem reads as such only to clinical readers.
- **Anyone who can view records can open a summary by its address**, at their own level. Its PDF needs `generate-summary`, or that the summary was shared with them.
- **Sharing twice changes nothing** and sends no second notice. A template's name can be used once. Neither needs an `Idempotency-Key`.
- **The verification code identifies a summary.** Verify a Document (Module D2) checks it, and says only that the summary was generated here and when.
- **`System.Security.Cryptography.Pkcs` is raised to 10.0.16.** PDFsharp asks for 8.0.1, which has known vulnerabilities, and CI refuses those.
- **The `DCL` counter comes with Part D**, which uses it.

### Module C2: medical summaries, pages

| Where | What |
|---|---|
| `actions/medicalSummary/SummarySetupPage` | `/crew-medical-records/{crewId}/summary/new`: type, period, sections, output format, notes, templates and the live preview |
| `actions/medicalSummary/SummaryResultPage` | `/crew-medical-records/summaries/{id}`: the saved summary, Print, Download PDF, Share Internally |
| `SummaryReport` | What a summary says. The result page and Preview Full Summary both use it |
| `services/summaries`, `services/summaryTemplates` | The API of section 12, with mocks |
| `components/data/DataTableCard` | A titled card around `DataTable` |

- **C-12 is done.** Quick Access and the preview panel open the setup page, with `generate-summary` instead of `export`. `GET /{crewId}/summary`, the print-only view and the access event `crew-record.summary-generated` are gone; the Audit Log still names old entries.
- **One read per period.** The preview answers every section the viewer may read, and the page shows the chosen ones. Ticking a section sends nothing, so the access log isn't filled with previews.
- **The output format is what happens first** on the result page: the PDF downloads, the print window opens, or the share dialog opens. The address then loses `?made=`, so a reload does nothing again.
- **There is no Save Summary button:** generating saves it, and the page says so.
- **Create Deployment Clearance** is shown when the summary says ready (Module D2).
- **Share Internally** says for each colleague whether they will see the clinical details.
- **Required sections can't be unticked**, and locked ones say why.
- **The bell** opens a shared summary. It shows the summary's number, never the crew member's name. Since Part D the bell also shows to users with `crew-records.view` or `crew-records.verify-clearance` only.
- **The page and the PDF use the same words:** "Ready with Restrictions", and "To be confirmed" for a certificate whose need is not settled.

### Module D1: deployment clearances, backend

| Where | What |
|---|---|
| `Domain/CrewRecords/DeploymentClearance.cs`, `ClearanceNumber.cs` | The clearance and its states, the deployment types and the revocation reasons |
| `DeploymentClearanceRules`, `DeploymentClearanceService` | Readiness, the latest Valid until, validity as it is now; every command |
| `Infrastructure/CrewRecords/DeploymentClearanceStore`, `Documents/ClearancePdfWriter` | Storage and the PDF |
| `DeploymentClearancesController`, `Hosting/VerifyAttempts` | The endpoints of section 12; at most 10 verifications a minute per user |
| Migration `DeploymentClearances`, `docs/operations/sql/deployment-clearances.sql` | The table, `Users.Title`, `Clients.ClearanceMaxMonths` (12), the approval subject and policy, the notices' subjects, the `DCL` counter. It can be run twice |
| `Permissions`, `SystemRoles` | The four codes of E10 and their grants, and `upload-certificate` for the Medical Officer |

**States**

| From | Command | Who | To |
|---|---|---|---|
| Draft | submit | creator | Pending Approval |
| Pending Approval | approve, reject | the chosen officer | Approved, Rejected |
| Approved | issue | creator or the officer | Issued |
| Draft, Pending Approval, Approved | withdraw | creator, or `revoke-clearance` | Withdrawn |
| Issued | revoke | `revoke-clearance` | Revoked |
| Issued | a replacement is issued | the system | Revoked, reason `reissued` |

"Expired", "not valid yet" and "not valid any more" are worked out when a clearance is read. Nothing changes on its own.

**Who reads what**

| Access | Sees |
|---|---|
| `view` | Status, dates, deployment, officer, and each required certificate's status and expiry |
| and `view-clinical` | Restrictions and the decision's and revocation's notes. The others' answers leave them out |
| `create-`, `approve-` or `revoke-clearance` | The verification code and the PDF of an issued clearance |
| `verify-clearance` only | The verification result: number, crew ID, name, vessel, dates, state. Never a reason |

- **A draft is its creator's.** Others see that somebody is preparing one, not what is in it.
- **An approver needs a job title**, set by an administrator. Without at least two officers, one of them with a title, a company can't issue a clearance, because nobody approves their own.
- **The file is written once**, when the clearance is issued. A file that is missing or changed in storage isn't served.
- **Outbox event** `DeploymentClearanceIssued`: the ids of the company, crew member and clearance, for a later Planning & Deployment integration.

### Module D2: deployment clearances, pages

| Where | What |
|---|---|
| `actions/deploymentClearance/DeploymentClearanceWizard` | The five steps on one page. Steps 1 to 3 edit the draft; after that it shows the clearance where it stands |
| `actions/deploymentClearance/ClearancePreview` | The document's contents beside the form, marked "DRAFT — not valid until approved", "NOT ISSUED YET" or "NOT VALID" |
| `actions/deploymentClearance/verify/ClearanceVerificationPage` | **Verify a Document**, with its own menu item |
| `actions/deploymentClearance/ClearanceApprovals` | The clearances on Approvals > Crew records, above the record updates |
| `services/deploymentClearances` | The API of section 12, with mocks |
| `pages/UsersPage` | Job title (C-13) |

- **Create Deployment Clearance** is on the hub's Quick Access, the preview panel, a summary that says ready, and a finalized request (C-14), there beside the handoff.
- **Next saves the draft**, because the checks are the server's. The address becomes the clearance's, so a reload opens it again.
- **Someone who can't be cleared** gets the reason, a link to the record, and no preview: "Cleared for deployment" is never on the screen for them.
- **Only the creator can notify Planning & Deployment**, once. Everybody else reads who that is.
- **A notice of an issued clearance** changes its words once the clearance stops being valid.
- **A user with `verify-clearance` only** sees Crew Medical Records in the menu with that one page.

## 15. Quick Access actions: verification

Checked 2026-12-31. "Browser" means a private copy of the application with its own database and made-up users.

| Check | Result | How |
|---|---|---|
| Upload a valid certificate | Filed; compliance updates | Browser |
| Upload an expired one, or a duplicate | The right result | Tests |
| A record update: sent, approved by another officer, the old certificate kept as history | Works | Browser (Part B) and tests |
| A record update by somebody with `apply-update` | Applied at once | Tests |
| Review due | Shows from its date on | Tests |
| A full summary as a Medical Officer, shared; a template saved and used | Works | Browser (Part C) and tests |
| A summary for a status-level reader, on screen and in the PDF | Readiness and validity only | Tests. HR has no access to crew records, so there is no such role to sign in with |
| The record changes after a summary was generated | The summary doesn't | Tests |
| A clearance with an expired certificate | Blocked until both expired certificates were renewed | Browser |
| Valid until | Not later than the first expiry | Browser and tests |
| Approval | Only the chosen officer; not the creator | Browser and tests |
| Issue | The PDF has the number, code, officer, title and time | Browser; the PDF was read |
| Notify, then revoke | The Manning Manager got both notices, and the page said revoked | Browser |
| Verification with a wrong code, and too many tries | "No document matches"; then refused for a minute | Browser |
| A user without access opens a clearance's address | No access | Browser |
| Every view, download, issue and verification is in the access log | Yes | Browser, then the log |
| Another company's data | Not found | Tests |
| Wording about authenticity, clinics or the law | None in the new flows | Search and tests |

The older record wizard still says "OCR auto-fill (coming soon)".

### Needs review before go-live

| Who | What |
|---|---|
| Business | The approval policies for updates and clearances, the 12-month limit, the deployment types, the revocation reasons, who may verify |
| Medical | What "ready" means for a clearance, the medical recommendation sentences, the document rules of record updates, which summary sections are clinical |
| Data Protection Officer | The section access map; that a clearance names the crew member and says "Cleared with restrictions"; that the PDF leaves the application's control; how long summaries, clearances and rejected or withdrawn updates are kept |
| Legal | Whether a typed electronic approval is enough for the company's use of the document |

### Left for later

- `TODO(ocr)`, and `TODO(pdf)` for the medical request's own reports, which still print.
- Sharing outside the company.
- A Planning & Deployment integration that reads the outbox event.
- Reminders for expiring certificates, clearances and due reviews.
- Non-medical certificates (E3).

## 16. Compliance Report and Medical History Review: Module 0

**Status:** decisions taken 2027-01-01, with the recommendations below, under the user's "full permission" to build. **Parts B, C and D don't start before the user confirms that the Data Protection Officer and the medical lead approved [section 18](#18-clinical-history-for-dpo-and-medical-approval).** All three store diagnoses, findings or reasons for a follow-up.

### 16.1 Prerequisites

Everything needed is present. These have another name, or a limit:

| The task asks for | What the repository has | Result |
|---|---|---|
| Compliance engine, hub, updates, summaries, clearances, next review | Built (sections 7 and 14) | Reused |
| Escalation matrix and lifecycle | Built, but **every escalation is a `ChangeRequest` of a medical request**, and `EscalationEvents.MedicalRequestId` is required | H9 |
| Medical request wizard for "Follow-up / Re-evaluation" | `MedicalRequestKind.FollowUp` exists; the wizard can't start as one (`TODO(follow-up-prefill)`) | H8 |
| Crew outbox notices | The dispatcher leaves every crew message waiting: crew members have no contact data and nothing sends them | H8 |
| HR Medical Coordinator | No such role. The Medical Officer is the only medical role | H5 |
| Field-level encryption | None (P0-5). Data Protection exists, for the sign-in cookie | H4 |
| Vitals | None anywhere | H4 |
| `AGENTS.md`, Level 3 evaluator, module availability check | Don't exist | As in section 1.1 |

### 16.2 Findings that shape the decisions

1. **The engine has three results, not four.** Its Action Required contains everybody whose required certificate is only *expiring*.
2. **The hub, the dashboard and Workforce Readiness already show a compliance percentage**, and W-2 made them agree. A report with another percentage would contradict them.
3. **The Administrator gets every permission** (`Permissions.All`). Without an exception, an IT administrator could read diagnoses.
4. **Readiness is used in six places** (hub, its trends, Workforce Readiness, PEME, the dashboard, clearances), all through `CrewCompliance.ReadinessOf`. A review's decision must be one of that rule's inputs, never a second rule.
5. **The hub already has a "Compliance Report" button**, which downloads a CSV of figures with `crew-records.export`.

## 17. Compliance Report and Medical History Review: decisions

### H1: compliance categories

Exclusive, checked in this order, on the client's date:

| Category | When |
|---|---|
| Non-Compliant | A critical requirement is expired or missing (the engine's result, unchanged) |
| Action Required | Otherwise, a required certificate that isn't critical is expired or missing |
| Compliant – Expiring Soon | Otherwise, a required certificate expires from today up to and including day 30 |
| Compliant | Otherwise |

- The hub's Action Required equals this report's Action Required **plus** Expiring Soon. The hub doesn't change.
- **The compliance rate counts only "Compliant"**, so it equals the hub's and the dashboard's. Expiring Soon is shown beside it.
- **Expiring in 30 Days** counts crew with a required certificate that is expiring, whatever their category: someone can have one expiring certificate and one missing. It is the hub's tile, so it can be higher than the donut's slice. The tile says so.
- **The at-risk list** has one row per required certificate that has expired, or expires within 30 days. Expired ones come first. A missing certificate has no date, so it isn't in it.
- **Everything reads one set of evaluated crew** (`ComplianceBoard`): filters, tiles, donut, bars, list, vessels, insights and files. The rows are kept for a minute per company; filters are applied in memory.
- **Record Type** keeps crew who need that certificate, and limits the bars and the at-risk list to it. **Clinic** is the clinic of the current examination. **Vessel** is the current assignment.
- **By vessel** also gets an Action Required column, because the task's three columns wouldn't add up to the total. Crew without a vessel have a row of their own.
- **Trends** compare the end of the period with the end of the one before, with the same crew, as on the hub.

### H2: files

- **CSV, no Excel library.** ClosedXML is the candidate (MIT, read on nuget.org 2027-01-01). It would bring seven more packages, one of them SixLabors.Fonts, for nothing the CSV can't hold. Excel opens the CSV.
- **CSV:** one row per crew member: crew ID, name, rank, vessel, category, medical status, certificates valid, certificates required, next expiry, next review. At most 5,000 rows. `CsvWriter` escapes formulas.
- **PDF** with PDFsharp-MigraDoc 6.2.4, already approved: the figures, certificates, vessels, and the first 200 at-risk rows, saying how many more there are.
- **Readiness level only, also for medical staff.** Each file is logged before it is sent.
- Medical History files (Part C): crew ID, name, vessel, review status, risk level, dates. **No diagnosis, medication, allergy, vital or finding in any file.**

### H3: Schedule Review and Share Internally

- `ReviewTask`: type (Compliance or MedicalHistory), the report's filters, due date, 1 to 10 reviewers, notes, status (Open, Done, Cancelled). Overdue is worked out on read. **Nothing runs on its own.**
- Reviewers must be active users who can open the report. They get an in-app notice when it is scheduled.
- A reviewer or the person who scheduled it can mark it done or cancel it.
- The banner shows the earliest open review.
- **The notes may not hold medical details.** The form says so, and the change history masks them.
- **Share Internally** stores the filters and period and sends a notice. Each reader sees the report as it is when they open it, and needs their own permission.

### H5: review cases (Part C)

`MedicalHistoryReview`: crew member, type, status, reviewer, date, risk level, key findings, decision, conditions or reason, next review date.

| From | Command | To |
|---|---|---|
| Pending Review (worked out on read, or created by hand) | start | Under Review |
| Under Review | submit | Pending Approval |
| Pending Approval | approve (last step), reject | Completed, Under Review |
| Under Review | defer | Deferred |
| Deferred | resume | Under Review |

- **The queue's Pending Review rows** come from the next review date (from 30 days before it), a MedicalHistory review task, or a record entry newer than the last completed review. No job writes them. One open review per crew member.
- **Risk level has no default and no suggestion.** It is "Not Set" until the physician chooses.
- **Key findings are clinical**, and encrypted like section 18.
- **Approval steps:** the mockup shows four. "Medical Review Completed" is the submission itself and "Finalized" is the result, so two steps remain: Findings Validated, then Approval. **Seed one step, a second Medical Officer.** Two would need three medical officers, because nobody decides twice. A company can add the second step to its policy. HR can't validate findings: HR may not read them.
- The reviewer never approves their own review. That isn't configurable.

### H6: effect on readiness (Part C)

The latest completed review is stored on the profile and becomes an input of `CrewCompliance.ReadinessOf`:

| Decision | Readiness | Compliance |
|---|---|---|
| Approve | By the existing rules | Unchanged |
| Approve with conditions | Ready with Restrictions, if the rules would say Ready | Unchanged |
| Defer | **Not Ready**, reason "information pending" | Unchanged |
| Not approved | **Not Ready**, even with valid certificates | Unchanged |

- **A review can only lower readiness.** Approve never makes someone ready whose certificate has expired.
- **A newer examination ends the effect** of Defer and Not approved only after another review. Somebody medical must look again.
- The readiness screens keep their words. "Pending information" is a reason, not a fifth readiness, because six places know four.
- **An issued clearance is flagged, not revoked.** A clearance already reads "not valid any more" the moment the crew member isn't ready (E6), so this needs no new code. Revoking stays a person's decision with a reason, and nothing has to be reissued if the review is corrected.

### H7: insight rules

| Rule | Data |
|---|---|
| Compliance rate and its change | Categories of H1 |
| Crew with a certificate that expires within 30 days | Certificate dates |
| The vessel with the lowest compliance | Categories; at least two vessels, and one below 100% |
| Renew the expiring, resolve the non-compliant, contact clinics | The same counts; "contact clinics" when an expiring certificate's crew has an open request |
| Reviewer-set risk, or "Risk not set" | What the physician chose |
| Vitals outside the reference range, as a count | The last reading against the configured range |
| Follow-up due, certificate renewal due, all required certificates valid | Dates |

**No rule reads a diagnosis, medication or allergy. No rule turns a vital into a risk, a fitness or a decision.**

### H8: follow-ups (Part D)

- `MedicalFollowUp` belongs to a crew member, and to a review when it came from one. Its requirements have type, activity, reason, due date, priority and status. Overdue is worked out on read: after the due date, not on it.
- Activity, reason and result note are clinical, and encrypted.
- **"Create medical request"** starts the wizard as Follow-up, with the crew member filled in, and links both. The requirement's text is **not** copied into the request, because people without clinical access read requests. Finalizing the request completes the requirement, in the same transaction.
- **The crew notice** is an outbox message with ids and the date only. **Nothing delivers crew messages yet**, and the screen must say "will be sent when crew messages are set up" instead of "sent".

### H9: escalating a review case (Part D)

- **A table of its own**, `ReviewEscalations` with events, reusing the matrix, working hours, recipient rules and deadlines (`EscalationRules`, `EscalationAssignment`). Making `ChangeRequests.MedicalRequestId` optional would touch every query of the request actions, for rows they must never show.
- The matrix's recipients (Team Lead, HR Manager, Operations Head) aren't medical. They read: crew ID, level, priority, deadline, a reason **from a list**, and nothing typed by hand.

### H10: permissions

| Task name | Code | Part | Proposed for |
|---|---|---|---|
| ViewComplianceReport | `crew-records.view-compliance` | A | Medical Officer |
| ExportComplianceReport | `crew-records.export-compliance` | A | Medical Officer |
| ScheduleReview | `crew-records.schedule-review` | A | Medical Officer |
| ViewMedicalHistory | `crew-records.view-history` | B | Medical Officer |
| EditMedicalHistory | `crew-records.edit-history` | B | Medical Officer |
| ReviewMedicalHistory | `crew-records.review-history` | C | Medical Officer |
| ApproveMedicalHistoryReview | `crew-records.approve-history-review` | C | Medical Officer |
| ManageFollowUps | `crew-records.manage-follow-ups` | D | Medical Officer |
| EscalateReviewCase | `crew-records.escalate-review` | D | Medical Officer |

- **No role gets any of them without a separate yes.** The Medical Officer got the three of Part A on 2027-01-02. The six of Parts B to D are still only proposed.
- **The six of Parts B to D are left out of the Administrator role** (finding 3). An administrator who gives themselves a medical role can be seen in the change history.
- All need `crew-records.view`. Those of Parts B to D also need `view-clinical`.

### Changes to existing behaviour

| # | Change | Part |
|---|---|---|
| C-16 | Quick Access "Compliance Report" opens the page for users with `view-compliance`. Everyone else keeps today's CSV button | A |
| C-17 | `InAppNotifications` can be about a review task or a shared report | A |
| C-18 | The Administrator role no longer means literally every permission | B |
| C-19 | `ReadinessOf` also reads the latest review decision. Without reviews nothing changes | C |
| C-20 | The request wizard can start as a Follow-up | D |

## 18. Clinical history: for DPO and medical approval

**Not approved yet. Nothing of it is built.** To confirm: that the company may collect each field, for the purpose stated.

| Record | Field | Purpose | Encrypted |
|---|---|---|:-:|
| Condition | Name, optional code | Know what may limit duties on board | ✓ |
| | Year diagnosed | Tell a long-standing condition from a new one | ✓ |
| | Status: Active, Controlled, Resolved | Whether it still matters | |
| | Notes | Context for the next physician | ✓ |
| Medication | Name, dose, frequency | Supply and safety on board | ✓ |
| | Purpose | Link it to a condition | ✓ |
| | From, until | Show only what is taken now | |
| Allergy | Substance, reaction | Emergency care | ✓ |
| | Severity: Mild, Moderate, Severe | Emergency care | |
| Immunization | Vaccine, dose number | Requirements of flag states and ports | ✓ |
| | Date, next due | When to renew | |
| | Certificate, if one is filed | Avoid entering it twice | |
| Vital reading | Type: blood pressure, BMI, fasting blood sugar, total cholesterol | Monitoring between examinations | |
| | Value, unit | Monitoring | ✓ |
| | Measured at, source: typed from a clinic report, or measured in-house | Order and reliability | |
| Examination finding | Text, linked to a record entry | What the physician noticed | ✓ |
| Every record | Who entered it and when; earlier versions | Accountability | |

- **Source:** typed in by a medical officer. Nothing is copied from medical requests, because their results are coded and hold no values. Date, author and crew member aren't encrypted, so the lists can be read and audited.
- **Coding:** free text with an optional code. No code list is required.
- **Left out on purpose:** HIV status (RA 11166), mental health notes, pregnancy, family history, genetic data, social habits. The form warns against typing them. **Medical and DPO to confirm.**
- **Encryption:** AES-256-GCM from .NET itself, no new package. The key comes from the secret store, never from the database or the repository. Each value stores its key's id, so keys can be rotated, and is bound to its company and row, so a copied value can't be read elsewhere. Data Protection isn't used: it is meant for short-lived data, and its keys sit in the same database.
- **Consequence:** encrypted text can't be searched or sorted in the database, and **a lost key means lost history**. The key needs its own backup, apart from the database's.
- **Retention:** `TODO(retention)`. The DPO decides how long after someone leaves.
- **Reference ranges**, seeded for medical review, adults: systolic 90–129 and diastolic 60–84 mmHg; BMI 18.5–24.9; fasting blood sugar 70–99 mg/dL; total cholesterol under 200 mg/dL. They only label a value "Within range" or "Outside range".

**Questions for the DPO**

1. Is the lawful basis consent or occupational health, and who collects it?
2. May medical officers ashore read the full history of crew they don't examine?
3. How long is it kept?
4. Who holds the encryption key and its backup?

**Questions for the medical lead**

1. Are the fields, the four vitals and the ranges right?
2. Is one second medical officer enough to approve a review (H5)?
3. Should Defer make somebody Not Ready (H6)?

## 19. Compliance Report and Medical History Review: contract

Base address `/api/crew-medical-records`, with the rules of section 4.

**Part A.** Every endpoint needs `crew-records.view` and `crew-records.view-compliance`. Filters: `from`, `to`, `vessel` (id, or `none`), `certificateType`, `clinic` (id), `category` (`compliant`, `expiring-soon`, `action-required`, `non-compliant`).

| Endpoint | Also needs | Notes |
|---|---|---|
| `GET /compliance` | | Tiles, categories, bars, vessels with their total, insights |
| `GET /compliance/filters` | | Vessels, certificate types, clinics |
| `GET /compliance/at-risk?page=&pageSize=` | | Logged with the crew ids shown |
| `GET /compliance/crew/{crewId}` | | The detail card; logged |
| `GET /compliance/export.csv`, `/compliance/export.pdf` | `export-compliance` | 400 `export-too-large` |
| `GET /compliance/share-options`, `POST /compliance/share` | | `{ userIds, scope }`, at most 20 |
| `GET /compliance/shares/{id}` | shared with the user, or by them | `{ scope }` |
| `GET /review-tasks?type=compliance` | | Open ones first, by date |
| `GET /review-tasks/options` | `schedule-review` | Who can be a reviewer |
| `POST /review-tasks` | `schedule-review` | `{ type, dueOn, reviewerIds, scope, notes? }`; `Idempotency-Key` |
| `POST /review-tasks/{id}/complete`, `/cancel` | a reviewer or the scheduler | `{ version }` |

Insights are part of `GET /compliance`, not an endpoint of their own: they come from the same rows, and a second request could disagree with the first.

**Parts B to D**, when approved: the task's endpoints, except that review tasks are the ones above, and escalation has its own:

| Endpoint | Needs |
|---|---|
| `GET`, `POST`, `PATCH /{crewId}/history/{conditions\|medications\|allergies\|immunizations\|vitals\|findings}`, `GET /{crewId}/history/summary` | `view-history`; to change, `edit-history` |
| `GET /history-reviews`, `/history-reviews/dashboard`, `/{id}`, `/{id}/insights` | `view-history` |
| `POST /history-reviews`, `PATCH /{id}`, `POST /{id}/submit`, `/defer`, `/resume` | `review-history` |
| `POST /history-reviews/{id}/approve`, `/reject` | the step's approver |
| `GET /follow-ups`, `/follow-ups/insights` | `view-history` |
| `POST /{crewId}/follow-ups`, `PATCH /follow-ups/{id}`, `POST …/requirements/{reqId}/complete`, `POST /follow-ups/{id}/medical-request` | `manage-follow-ups` |
| `POST /history-reviews/{id}/escalations`, `POST /review-escalations/{id}/{acknowledge\|resolve\|escalate}` | `escalate-review`; its recipient |

**Browser addresses:** `/crew-medical-records/compliance`, `/crew-medical-records/history-review`.

## 20. Compliance Report: what is built

Part A, built 2027-01-01. Parts B to D are not started.

### Module A1: backend

| Where | What |
|---|---|
| `Domain/CrewRecords/ReviewTask.cs` | `ReviewTask` and `ComplianceShare`. Both keep the report's filters, never its figures |
| `Application/CrewRecords/ComplianceBoard.cs` | Every figure, computed from one set of rows, so the tiles, donut, table and insights can't disagree. No database access: tested against a hand count |
| `Application/CrewRecords/ComplianceReports.cs`, `ReviewTasks.cs` | The two services. The rows are kept for 60 seconds per company |
| `Infrastructure/Documents/CompliancePdfWriter.cs` | The PDF. It names at most 200 at-risk rows and says so; the CSV has everyone |
| `Api/Controllers/ComplianceReportController.cs` | The endpoints of section 19, part A |
| Migration `ComplianceReviews`, `docs/operations/sql/compliance-reviews.sql` | Two new tables, and two columns on `InAppNotifications` |

The Administrator and the Medical Officer have the three new permissions. The Medical Officer got them on 2027-01-02 (H10). No other role has them.

### Module A2: page

`features/crew-medical-records/compliance/`, at `/crew-medical-records/compliance`.

- The filters, the list's page and the chosen crew member are in the address. `?shared=<id>` loads the filters somebody shared and then shows them as an ordinary address.
- "Date Range" is the period the trends compare, named "Trend period" as on the records hub. The figures are always today's.
- The list shows expired and expiring certificates. A missing certificate has no date, so it is in the crew member's details, and the intro says so.
- The detail card stands beside the list and says to choose somebody until somebody is chosen.
- Print Report prints the page on A4: the filters in words, without buttons, with tables instead of the cards that narrow screens get.
- `TODO(reminders)` in `ComplianceInsightsCard.tsx` marks where automated reminders would go. There are no background jobs yet, so nothing on screen promises them.
- `DataTableCard` takes an optional totals row, as `DataTable` already did.

### Verification

| Check | Result | How |
|---|---|---|
| Categories are exclusive and add up; every figure matches a hand count with a fixed clock | The right result | Unit tests |
| Filters, the 30-day boundary, certificates that aren't medical left out | The right result | Unit and database tests |
| CSV and PDF hold readiness only; CSV escaping; one audit entry per file, with a count and no names | The right result | Tests and browser |
| Another company's crew member, review or share | Not found | Database tests |
| A review is scheduled once per attempt; only a reviewer or its scheduler closes it | The right result | Tests and browser |
| The shared link opens the report with the same filters for the person it was shared with | The right result | Browser |
| Somebody without the permission opens the address | "Your role does not include this page" | Browser (HR Manager) |
| Request Renewal opens the request wizard for that crew member | The right result | Browser |
| The print layout at A4 width, about three pages | The right result | Browser, with the print styles applied |
| A 375-pixel screen | Cards, nothing wider than the screen | Browser |

The browser check ran on a private copy of the app with its own database and made-up users, 1,248 fictional crew.

Not checked: the page on real paper, and a screen reader.

## 21. Full crew record: what is built

`/crew-medical-records/{crewId}`, opened by View Full Record. Before, it said "coming soon". The page is in `frontend/src/features/crew-medical-records/record/`, with its texts in `i18n/record.en.ts`. There is no new endpoint, permission, table or dependency.

- **At the top:** name, crew ID, rank, assignment, medical status, compliance and next expiry. All of it is status level.
- **Actions:** the preview's own, by the same permissions, plus Upload Certificate and a link to the crew member's open record requests. The preview and the page share `RecordActions`, `RecordNotices` and `RecordSection`, so they can't drift apart.
- **Sections:** Certificates & Clearances, Medical History, Examinations and Attachments. `?tab=` names the open one, so a link can point at it.
- **It asks for one section at a time**, from `GET /{crewId}/preview?tab=`. The server leaves clinical parts out without `view-clinical`, and the access log says which section was read. The log's text starts with "preview:" for both the panel and this page.
- **An unknown, inactive or other company's crew member** gets "This record is not available" and a way back.

Medical History here is the list of examinations and filings that the preview already showed. Conditions, medication, allergies and the rest of clinical history still wait for the approval of [section 18](#18-clinical-history-for-dpo-and-medical-approval).

**Not built:** a list of a crew member's medical summaries and deployment clearances. Today they open from notices, approvals and links only. It needs a new endpoint and a decision on who sees which ones.

**Checked** in the browser on a private copy with made-up data: every section, setting the next review, the upload form opening for the right crew member, an unknown crew member, a 375-pixel screen, and a role without clinical access, which saw "Restricted" in the three clinical sections.
