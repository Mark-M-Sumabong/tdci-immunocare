# Crew Medical Records: records hub and Create Medical Record wizard

**Status:** Module 0 approved 2026-12-29, all recommendations included. Parts A to C (modules A1 to C2) are built. Part D, the verification, was finished 2026-12-30: [section 8](#8-verification-part-d). [Section 7](#7-what-is-built) says what each module holds. The three grants (Q13) were approved 2026-12-29.

Two features share this document:

- **The hub** at `/crew-medical-records`: tiles, compliance, filters, a table, a preview panel, exports.
- **The wizard** at `/crew-medical-records/new`: five steps that create, update or add to a crew member's record.

They are built in four parts, with a review after each: A foundation, B hub, C wizard, D verification.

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
- **Medical status** comes from the latest active `MedicalRecord` entry by exam date: Fit to Work, Fit with Restrictions, Unfit or Pending Update (outcome Pending). With no entry it is No Record.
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
| **Generate Medical Summary** | One crew member: identity, status and certificates. With clinical access also history, restrictions and examinations | Print view, saved as PDF by the browser |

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
| `GET /{crewId}/summary` | `export` | The print view's data. Replaces `summary.pdf` |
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

**Access events:** `crew-records.listed`, `crew-record.viewed`, `crew-record.clinical-viewed`, `crew-record.file-viewed`, `crew-record.file-downloaded`, `crew-records.exported`, `crew-records.report-exported`, `crew-record.summary-generated`, `crew-record.refused`.

**Browser addresses:** `/crew-medical-records`, `/crew-medical-records/new`, `/crew-medical-records/new?draft={id}`, `/crew-medical-records/{crewId}` ("Coming soon").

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

- **An Unfit exam ends a Fit-to-Work Clearance decided on or before its own day.** What counts is the day of the clearance's exam, not the later day the results were released. A second exam on the same day can clear the crew member again. An old Unfit exam that is entered late doesn't end a newer clearance.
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
| `CrewMedicalRecordsController` | `/dashboard` with a range, the two tabs, both `content` addresses, `/export.csv`, `/compliance-report`, `/{crewId}/summary` |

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
| `features/crew-medical-records/hub/` | The page: tiles, donut, bars, insights, filters, table, preview panel, Quick Access, Request Record Update, the printed summary |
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
- **The medical summary is printed by the browser**, which can also save it as PDF.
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
- `TODO(pdf)`: Generate Medical Summary prints from the browser.
- `TODO(photo)`: initials until the crew data has photos.
- The View Full Record, Medical History, Certificates & Clearances and Record Requests pages are placeholders.
- Expiry reminders: expiry is worked out when read, and nobody is told.
