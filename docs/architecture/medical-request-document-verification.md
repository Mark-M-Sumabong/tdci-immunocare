# Medical Request: document verification on the Documents tab

**Status:** Module 0 approved on 2026-12-18 (D1 to D7 and the eight changes). Modules 1 to 6 are built; the dev database was migrated on 2026-12-18. The browser check (section 6) passed on 2026-12-19, on MR-2026-001956 and a new PEME request.

This extends the Documents tab shipped in `0f8ac60` (medical-request-documents-tab.md, epic IM-170). It adds a required-documents checklist, a verification status per document, Verify, Reject, Replace, upload of missing requirements, applicability overrides for Conditional requirements, and generated compliance notes. The contract is in medical-request-detail.md, section 14.

**The Overview and Request Details tabs don't change, for any status.** Every change to something that already exists is listed in section 3 and needs approval.

## 1. Audit of the repository (2026-12-18)

### 1.1 The task's prerequisites, and what stands in for each

| Prerequisite in the task | In the repository | What this feature uses |
|---|---|---|
| (tab, status) layout config with regions and fallbacks | Only the Overview has per-status layouts (`OverviewLayouts`) | One server-side section list for this tab (`DocumentsTabLayout.Default`), the same idea as `OverviewLayouts`, with one layout for every status |
| `TabSectionsRenderer` | Missing | `DocumentsTab.tsx` renders its own sections, as Overview and Request Details do |
| `DataTableCard` | Missing | `DocumentRowsTable` (shipped in `0f8ac60`), extended with row actions |
| `SummaryStatPanel` | Missing | Not needed: the layout has no stat panel |
| `KeyValueCard` | Exists | Not needed by these sections |
| Document status Draft / Final / Superseded | Not stored. "Final" means "linked to the results or uploaded at results-clearance" (R12, F4) | Section 2, D2 |
| Required-document rules | `PackageRequiredDocumentTypes` (package → type, all required at Step 4) and `FinalDocumentRequirements` (release, F4) | D1 extends the first |
| Stage upload action | `POST /{id}/documents`, from Approved onward only (`StageDocumentService.StageOf`) | D3 |
| `ViewClinicalDocuments` | `medical-requests.view-clinical-documents`, decided by `ClinicalAccess.CanRead` | D7 |
| AGENTS.md | Not in the repository | The conventions in `docs/architecture/` |
| Level 3 evaluator, module availability check | Not in the repository | `[RequirePermission(medical-requests.view)]` (module access is the module's `.view` permission) plus decision 8 visibility, as every request endpoint |
| Permission catalog publication | Permissions are code constants (`Permissions.cs`); roles are stored per client | A new constant, granted to no role; Administrator has it by definition |

### 1.2 What exists that this builds on

- **Attachments:** `MedicalRequestAttachment` with `Stage`, `IncludeInRequest`, soft delete, `CreatedBy`, and an `xmin` concurrency token (`Version`). Its change history is written automatically, with the file name masked.
- **Required documents at Step 4:** `PackageRequiredDocumentTypes`. For `PEME-SEAFARER-STD` the standard list is Crew Information Sheet, Previous Medical Record, Valid ID / Passport and Vaccination Record, **all required to submit** (submission readiness). A client whose list already exists keeps it (`StandardDocumentTypeSync`).
- **Document types that exist:** `CREW_INFO_SHEET`, `PREVIOUS_MEDICAL_RECORD`, `VALID_ID_PASSPORT`, `VACCINATION_RECORD`, `OTHER`, and the clinic and results types. **There is no "Request Form (PEME)" or "Initial Requirements Checklist" type.**
- **Inputs for conditions:** purpose, package, services, priority, and the deployment (vessel name, joining date, position). **There is no flag state, vessel type or crew date of birth** anywhere in the database.
- **Approve:** `RequestDecisionService` (pending approval, approver, four-eyes, `Idempotency-Key`, stale version). It has no document check. The "Required documents verified" checklist in the task isn't in the code.
- **Idempotency:** each change row carries its `IdempotencyKey`; a repeat with the same key answers the first result (approve, cancel, edit, schedule changes).
- **Closed requests:** `ClosedRequests` refuses changes to Completed, Rejected and Cancelled requests with `request-closed`.
- **Roles:** Administrator, Medical Officer, Crewing Officer, Viewer. **There is no HR Manager role.**
- **i18n:** `dt(key)` reads `medicalRequests.detail.{key}`, so the task's `medicalRequests.detail.documents.*` is a `documents` block in `detail.en.ts`.

## 2. Decisions (each with my recommendation)

### D1: requirement levels, conditions and the snapshot

**Levels.** Add `Level` (Required, Optional, Conditional) to `PackageRequiredDocumentTypes`, default **Required**, so every existing row keeps its meaning. Only Required, and Conditional that applies, count toward "complete". Step 4 readiness blocks submission only on **Required**; Optional and Conditional never block it.

**Condition rule** (Conditional rows only), stored as JSON:

```json
{ "all": [ { "input": "flagState", "op": "in", "values": ["PA"] } ], "note": "flag-state" }
```

- `all`: clauses that must all hold.
- `input`: one of `purpose`, `package`, `service`, `priority`, `flagState`, `vesselType`, `crewAge`.
- `op`: `in` or `notIn` for codes; `gte` or `lte` for `crewAge`.
- `note`: a text key that explains why the requirement applies (for the Missing row's remark and the notes).

**Evaluator** (pure): Applies, DoesNotApply or **Unknown**. It returns Unknown when a clause needs an input that is missing and the other clauses don't already decide it. An Unknown requirement shows as **To Be Confirmed**, never as Missing.

**Where the inputs come from:**

| Input | Source | Available |
|---|---|---|
| purpose, package, service, priority | The request | Yes |
| flagState | **New nullable `Vessel.FlagState`** (ISO 3166 alpha-2), through the request's deployment | Only once set |
| vesselType | None | No: always Unknown |
| crewAge | None (no date of birth) | No: always Unknown |

**Recommendation:** add the nullable `Vessel.FlagState` column now, with no UI and no data. Until a vessel has one, the flag-state rule gives To Be Confirmed. For the Module 6 check (Panama), one dev vessel's flag would have to be set. **That is a change to dev data, so I'll ask before doing it.** vesselType and crewAge stay Unknown until crew and vessel master data exist.

**Snapshot.** A new table, `MedicalRequestDocumentRequirements`, is written by the submit command in the same transaction. One row per package requirement holds:
- the document type, level, condition JSON and evaluation;
- the override, if any (applies true/false, reason, by, at), and a version.

Later rule changes don't change a submitted request. **Backfill:** every submitted request gets a snapshot from its package's current rows, flagged `Backfilled`. A request without a package gets no rows: nothing is required, as today.

### D2: document status and verification status

**Document status** is derived, not stored:
- **Draft:** on a draft request (never shown here: drafts answer 404);
- **Superseded:** another document replaces it (D5);
- **Current:** otherwise.

I recommend not calling it "Final". "Final" already means a release document (R12, F4), and that badge stays as it is.

**Verification status** is stored on the attachment: **Pending Review**, **Verified** or **Rejected**, with who and when, an optional note, and the reason code and text when rejected.

- **Which documents:** only **request-creation documents** (the submission's and their replacements) are reviewed. Clinic and results documents belong to the scheduling, examination and results steps, and show "—" for review.
- **The Status badge** in the uploads table (one label, no combinations to learn):

| Document status | Verification | Badge |
|---|---|---|
| Current | Pending Review | **Pending Review** (warning) |
| Current | Verified | **Verified** (success) |
| Current | Rejected | **Rejected** (danger) |
| Superseded | any | **Superseded** (neutral; history only) |
| Current, not reviewed (later stages) | — | **Uploaded** (neutral) |

"Submitted" isn't used: every listed document was submitted, so it says nothing.

### D3: who verifies, when, and uploading before approval

- **Permission:** a new `medical-requests.verify-documents`, granted to no role. Administrator has it by definition; others get it when an administrator assigns it. No HR Manager role is created.
- **Not your own upload:** the uploader can't verify or reject their own document (`own-upload`). **Recommended**, as with the four-eyes rule on approval. For the Module 6 check this needs a second user with the permission, assigned by you.
- **When:** while the request is **Pending Approval, Approved or Scheduled** (until check-in), and never on a closed request. After check-in the submission documents are history.
- **Replace and Upload missing requirement:** these need `upload-documents` too, over the same period. **This is the one place the shipped rules move:**
  - Today nobody can upload during Pending Approval, and attachments are locked at submission (decision 5).
  - The task's mockup uploads and replaces during Pending Approval.
  - **Recommendation:** allow it only through this tab's actions, as request-creation documents. The frame's `allowedActions` stay as they are, so the Overview's Upload button doesn't appear at Pending Approval and the Overview doesn't change. **Needs your OK.**

### D4: approval requires verified documents

**Recommendation: yes.** Approve refuses with 409 `documents-not-verified` while any Required, or Conditional-that-applies, requirement has no **Verified** current document. The response carries `missing: [{ documentType, state }]`, where `state` is `missing`, `pending-review` or `rejected`.
- **To Be Confirmed** (Unknown) doesn't block. Otherwise every PEME approval would need an override until flag states are filled in. It is listed in the compliance notes.
- **This changes the approve command**, and every Pending Approval request in the database would need its documents verified before it can be approved. **Needs your OK.**

### D5: replacing and history

- A new attachment gets `ReplacesAttachmentId`; the old one becomes Superseded. The replacement keeps the old one's type and starts at Pending Review.
- **Replace** is offered for a current request-creation document that is Pending Review or Rejected, not Verified (reject first if a verified one is wrong).
- Superseded documents don't count toward requirements and are hidden from the tables until **Show history** is on. They can still be viewed and downloaded through the existing content endpoint, which audits every read.
- **Met** = at least one current (not superseded, not deleted) document of the type that isn't Rejected. Pending Review counts as met (display), but only Verified passes the approval check (D4).

### D6: generated compliance notes

Each note is built on the server from the data, as a key plus parameters, in this order. Keys are under `medicalRequests.detail.documents.notes.*`.

| Key | When | Parameters |
|---|---|---|
| `allRequiredSubmitted` | Every Required and applying Conditional requirement is met | `purpose` |
| `missing` | Some are not met | `count`, `names` |
| `pendingVerification` | Some current reviewable documents are Pending Review | `count`, `roles` (the client's roles holding verify-documents; "an authorized reviewer" when none) |
| `rejectedReplace` | Some are Rejected | `count` |
| `allVerified` | Every Required and applying Conditional requirement has a Verified document | — |
| `conditionalExplain` | Per Conditional requirement that doesn't apply or is To Be Confirmed | `name`, `condition` (the rule's `note` key, e.g. "the vessel's flag state requires it") |
| `toBeConfirmed` | Some requirement is To Be Confirmed | `count` |

`allRequiredSubmitted` and `missing` exclude each other, as do `allVerified` and `pendingVerification`.

### D7: clinical rows

The task's rule applies: a user without `view-clinical-documents` gets **no clinical rows and no file names** in any table on this tab. The rows are left out, not shown as "Restricted". Clearance documents follow `ClinicalAccess` the same way.
- Requirement rows for a clinical type still show met or not met, without file names. Today every requirement type is Standard, so this is a safeguard.
- When a response does include readable clinical rows, the endpoint writes `medical-request.clinical-documents-listed` with the request and attachment ids, never names.
- **This changes the shipped Documents tab,** which shows a "Restricted" row today. The Overview and Request Details keep their restricted rows unchanged.

## 3. Changes to existing behaviour (each needs your OK)

1. **Step 4 readiness:** only Required rows block submission (D1).
2. **Submit (Step 5):** writes the requirement snapshot in its transaction (D1).
3. **Seed for `PEME-SEAFARER-STD`**, marked for business review:
   - Request Form (PEME) and Initial Requirements Checklist are **new types**, Required;
   - Crew Information Sheet and Valid ID / Passport stay Required;
   - Previous Medical Record becomes **Optional**;
   - Vaccination Record becomes **Conditional** (flag state PA, as the example).

   New drafts of this package then **can't be submitted** without the two new types.

   The level changes are applied only where the client's list is still exactly the standard one; a client's own list isn't touched. That is the one update to existing rows, so it needs your OK.
4. **Uploads during Pending Approval**, only through this tab's actions, and relaxing decision 5's lock for request-creation documents (D3).
5. **Approve** refuses with `documents-not-verified` (D4).
6. **The shipped Documents tab:**
   - clinical rows are left out (D7);
   - the Document Summary card gives way to the task's sections, with the Request Timeline and Next Action on the right;
   - the stage-grouped table becomes the Uploaded Documents section (stage headings kept).
7. **`Vessel.FlagState`**, a new nullable column (D1).
8. **Backfill of verification statuses:**
   - documents of requests **past approval** (Approved through Completed) become **Verified**, with no reviewer, flagged backfilled;
   - documents of Pending Approval requests, and of requests closed before approval, become **Pending Review**.

   Past-approval requests were approved on these documents, so marking them Pending would put every running request into a review queue it can't act on.

## 4. Modules

As in the task. No new dependency; one migration plus an idempotent reviewed script; a new permission granted to no role.

| # | Module | Notes |
|---|---|---|
| 0 | Audit, decisions and contract | This document and medical-request-detail.md section 14 |
| 1 | Domain and application | Levels, condition evaluator, snapshot, verification transitions, the four commands, the approve check (if D4 is approved), section builders and notes; regression tests for the Overview and Request Details |
| 2 | Infrastructure | Columns, snapshot table, `Vessel.FlagState`, seed (section 3.3), rejection reasons, backfill (section 3.8), migration and reviewed script |
| 3 | API, authorization and audit | The tab and action endpoints, the permission, the audit, closed-request refusals, integration tests |
| 4 | Frontend building blocks | `RequirementChecklist`, row actions for `DocumentRowsTable`, `ReasonDialog`, the new `StatusBadge` labels |
| 5 | Frontend tab and actions | The sections, the four dialogs, Upload with missing requirements first, Show history, refreshes after each action |
| 6 | Verification and docs | Full checks, the manual end-to-end run, docs and the final report |

### 4.1 Module 1, as built

- **Domain:** `DocumentVerification.cs` (levels, applicability, verification status, review actions, the requirement snapshot, the review history, the rejection-reason lookup); verification fields and `Verify`/`Reject`/`StartReview` on `MedicalRequestAttachment`; `Level` and `Condition` on `PackageRequiredDocumentType`; `Vessel.FlagState`.
- **Requirements:** `DocumentRequirements.cs`: the condition rule, the three-valued evaluator and the snapshot builder.
- **The tab:** `DocumentReview.cs`: facts, `DocumentReviewRules` (the one place who may do what), the seven sections built one by one (`DocumentsTabBuilderV2`, next to the shipped builder until Module 3 switches the endpoint) and `ComplianceNotes`.
- **Commands:** `DocumentReviewCommands.cs`: `DocumentReviewService` with verify, reject, replace, set applicability, upload a missing requirement and the rejection reasons, over `IDocumentReviewStore` (implemented in Module 2).
- **Approve (D4):** `DecideOutcome.DocumentsNotVerified` with `missing`; `IRequestDecisionSession.UnverifiedDocumentsAsync`, which returns nothing until Module 2 reads the snapshot. The API maps the outcome to 409 already.
- **Permission:** `medical-requests.verify-documents` in the catalog, granted to no role; `RequestViewerContext.CanVerifyDocuments`.
- **The requirement upload is its own command**, not a change to `StageDocumentService`. So the frame's stage upload, and its `documents-closed` answer at Pending Approval, stay exactly as they are.
- **Database tests** failed with `PendingModelChangesWarning` until Module 2's migration added the new columns; they pass again since Module 2.

### 4.2 Module 2, as built

- **Schema (`DocumentVerification` migration):**
  - `Vessels.FlagState` (`char(2)`, `^[A-Z]{2}$`);
  - `PackageRequiredDocumentTypes.Level` (default `Required`) and `Condition` (only on Conditional rows);
  - the attachment's review columns, with checks: a review only on request-creation documents, a reason code only when Rejected, a reviewer and time on every verdict except a backfilled Verified;
  - `ReplacesAttachmentId` → the same request's attachment, unique, so a document is replaced once;
  - new tables `MedicalRequestDocumentRequirements` (one row per type, xmin version, override checks), `MedicalRequestDocumentReviews` (one row per key, a target check per action) and `DocumentRejectionReasons`.
- **Data (`DocumentVerificationData` migration)**, each statement safe to run twice:
  - the rejection reasons and the two new document types for every client;
  - the snapshot backfill, taken **before** the package list changes, so a request keeps the list it was submitted under (until now every row was Required; Conditional rows would be Unknown);
  - the verification backfill (section 3.8);
  - the PEME list change, only where a client's list is still exactly the old four, all Required;
  - the append-only trigger on the review history.
- **Start-up sync:** new clients get the rejection reasons and the new PEME list with its levels.
- **Stores:**
  - submission writes the snapshot (with the vessel's flag state through the deployment) and starts the review of the request-creation documents, in the submission's save;
  - `DocumentReviewStore` (row lock as every command, decision 8 visibility, review row in the same transaction);
  - `DocumentsTabStore` (the tab's reads);
  - the approve gate reads the snapshot under the decision's row lock;
  - a review key is a used key for every other command;
  - Step 4 lists only Required types;
  - the Overview's document list leaves superseded documents out, while the content endpoint still serves them.
- **Demo data:** seeded requests have no package and no documents, so they have no snapshot and nothing blocks their approval.
- **Tests:** the existing database tests submit the four Required types plus the others and verify the documents before approving. Seven new database tests cover submission, the gate, the own-upload rule, reject and replace, applicability, the requirement upload, the append-only history, the foreign keys and the backfill run twice.

### 4.3 Module 3, as built

- **The tab:** `GET /{id}/documents[?history=true]` now answers the seven sections (section 14.2). The shipped builder and its view (`DocumentsTab.cs`, with the "Restricted" rows and the Document Summary) are gone; the new builder took its name, `DocumentsTabBuilder`. The shipped builder's unit tests were rewritten against the uploads section, so stage order, uploader names, Final and clinical access stay covered.
- **Audit of the tab:** the view as the other tabs (decision 7); on every answer that lists readable clinical or clearance documents, `medical-request.clinical-documents-listed` with the ids in order (D7), fail closed like the clinical-results read.
- **Actions:** `DocumentReviewController`, mapping only. Each endpoint carries its permission (`verify-documents` or `upload-documents`), so a missing one is refused and logged by the filter as everywhere.
  - Success writes `medical-request.document-verified`, `medical-request.document-rejected` (with the reason code), `medical-request.document-replaced` (both ids), `medical-request.requirement-applicability-set` (`applies` or `does-not-apply`) or, for the requirement upload, the existing `medical-request.document-uploaded` (stage `request-creation`). A clinical document adds `, clinical`. Never a file name, note, rejection text or reason.
  - `own-upload` is logged as `access.denied`, a closed request as `medical-request.closed-change-refused`; `review-closed` and the state conflicts aren't logged, as the other commands' 409s aren't.
  - A replay answers the first result with `Idempotent-Replayed: true` and isn't logged again.
- **Tests:** 11 endpoint tests run the real service and permission filter over an in-memory store (every outcome, the logged details, the permission filter, multipart replace and upload). The Documents tab's endpoint tests were rewritten for the sections, the clinical listing log and `history`.

### 4.4 Module 4, as built

- **Audit event names:** renamed before anything was written with them, so they sit with the other request events: `medical-request.document-verified`, `medical-request.document-rejected`, `medical-request.document-replaced` and `medical-request.requirement-applicability-set`.
- **Types and client:** `requestDetail.ts` mirrors section 14.2 and 14.3 (`DocumentsTabSections`, a section with `error: true` typed as such). `RequestDetailService` gained the six actions; `documents()` keeps the shipped type until Module 5 switches the tab.
- **`DocumentRowsTable`:** an optional Status column (a row's `badge`) and optional row buttons after View and Download (`actions`, each with an accessible name that names the document). Both are opt-in, so the Request Details tab renders exactly as before.
- **`RequirementChecklist`:** the Required Documents Checklist on the existing `StatusChecklist`. Met is passed; a missing Required or applying Conditional one is failed; Optional, Doesn't apply and To Be Confirmed are pending, never failed (D1). The level and state are always written out, so nothing depends on the icon or colour. Never a file name (D7).
- **`ReasonDialog`:** the one dialog behind Verify (optional note), Reject (reason drop-down, text required for a reason that asks for it) and Set Applicability (Applies or Doesn't apply, reason required). One Idempotency-Key per attempt, reused after no answer; 400 field errors on their fields; `own-upload` explained; every 409 reloads the tab, with a separate message for a closed request or review. The refusal mapping (`reviewProblems.ts`) is shared with the upload dialogs in Module 5.
- **Texts:** `medicalRequests.detail.documents.*`: badges, verification statuses, levels, applicability, condition notes, remarks, the compliance notes (D6, with plurals), row buttons and the dialog. `documentReviewText.ts` turns the server's keys and parameters into text.

### 4.5 Module 5, as built

- **The tab** (`DocumentsTab.tsx`) renders the sections in the API's order: the checklist, uploads, verification, missing/pending and notes in the main column; the timeline and Next Action (the Overview's cards, unchanged) on the side. A section that failed on the server shows "This section could not be loaded" and the others still render. The shipped tab, its Document Summary and its texts (`documentsTab.*`) are gone.
- **Every button comes from `allowedActions`:** Verify, Reject and Replace on the uploads' rows; Upload and Set Applicability on the requirements; the same through the Missing / Pending rows (`review` offers Verify and Reject). The screen never decides who may act.
- **Dialogs:** Verify, Reject (the client's reasons, loaded on open) and Set Applicability on `ReasonDialog`; Replace and Upload in `DocumentFileDialog`.
  - **Upload lists the missing requirements first**, marked "(missing)" (the API offers Upload only on requirements not yet met). When the frame also allows the stage upload, the request's other document types follow.
  - A requirement type goes to the requirement upload; any other type goes to the unchanged stage upload. The Overview's and the header's Upload Document are untouched.
- **Show history** appears when there are superseded documents and reloads the tab with `?history=true`; the table then shows them with the Superseded badge.
- **After each action** a confirmation shows above the sections, and the frame and the tab reload (the Next Action, the approve gate and the header actions can change). After a conflict the tab reloads and the dialog stays open with its message.

### 4.6 Module 6, as built

- **Approve explains the documents gate:** a 409 `documents-not-verified` now reads "These documents must be verified before approval: Request Form (PEME) (missing); Valid ID / Passport (pending review)." and offers **Open the Documents tab**. Before, the dialog said the request had been changed by someone else. `ApiProblem` carries the 409's `missing` list. This is the one change to an existing dialog, approved with Module 5's report.
- **Dev database (2026-12-18, approved):**
  - the two migrations, through a reviewed idempotent script: 24 requests got their requirement list (all four Required, as submitted), 20 documents of requests past approval were backfilled Verified and 76 others started at Pending Review; the PEME list has its new levels and the two new types; every client has the five rejection reasons;
  - a new role **Document Reviewer** (`DOCUMENT-REVIEWER`) holding only `verify-documents`, assigned to Test Medical Officer, so documents uploaded by the administrator can be reviewed by someone else (D3). No existing role was changed;
  - **no Panama flag:** the dev database has no vessels, so `flagState` is always unknown and the Conditional row shows To Be Confirmed until Set Applicability decides it. Creating a vessel and a deployment was left out as test data nobody asked for.

## 5. Open questions

None beyond approving D1 to D7 and the eight changes in section 3. For the Module 6 check, I'll ask you before setting one dev vessel's flag to Panama and for a second user with `verify-documents`.

## 6. Verification

**Automated (2026-12-18):** backend build; 1203 unit, 377 integration and 154 database tests; no pending model changes; frontend type check, lint and build.

**In the browser** (`npm run dev -- --port 5174`, the API with `dotnet run`):

1. As the administrator, open a Pending Approval request (e.g. MR-2026-001950) → Documents. The checklist shows four Required types, all submitted; each uploaded document is **Pending Review** with no Verify or Reject (your own upload) and **Replace**.
2. As the approver (Test Medical Officer: approval is the Medical Officer's, not the administrator's), Approve from the header: the dialog lists the documents pending review and offers the Documents tab.
3. Replace one document: it becomes **Pending Review** again, and **Show history (1 replaced document)** shows the old one as **Superseded**, still viewable.
4. Sign in as Test Medical Officer (Document Reviewer). The same documents now offer **Verify** and **Reject**. Reject one with "Other" (details required): it shows **Rejected** with the reason, Missing / Pending says to replace it, and the compliance notes count it.
5. As the administrator, replace the rejected one; as Test Medical Officer, verify all four. The notes say every required document is verified, and Approve (by Test Medical Officer) goes through.
6. Create and submit a new PEME request: its checklist shows the two new Required types, Previous Medical Record as **Optional** and Vaccination Record as **Conditional, To Be Confirmed**. As Test Medical Officer, **Set Applicability** to Applies with a reason: the row becomes Missing and the uploader gets **Upload** for it, listed first as "(missing)".
7. A viewer without `view-clinical-documents` never sees clinical rows or names on this tab; each listing of readable clinical documents is in the access log as `medical-request.clinical-documents-listed`.
