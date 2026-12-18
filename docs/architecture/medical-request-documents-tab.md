# Medical Request: the Documents tab

**Status:** Module 0 approved on 2026-12-16 with the recommended answers (Q1 to Q11). Modules 1 to 3 built on 2026-12-16 and Modules 4 and 5 on 2026-12-18 (section 6). Module 6: the automated run passed; the browser checklist (section 7) is pending.

The tab at `/medical-requests/{id}/documents`, on the Request Full Details page (medical-request-detail.md). Today it shows the "coming soon" panel in `RequestDetailPage.tsx`. The header, summary strip, progress bar, tab bar and footer stay as they are; this feature only fills the tab's body.

No spec or mockup was given for this tab, so every layout choice below is a proposal (section 2).

## 1. Audit of the repository (2026-12-16)

### What exists

- **Attachments** (`MedicalRequestAttachment`): file name, content type, size, SHA-256, storage key (never returned), `Stage`, `IncludeInRequest`, soft delete, and `CreatedBy`/`CreatedAt` from `AuditableEntity`.
- **Stages** (`DocumentStage`, stored): `request-creation`, `clinic-scheduling`, `medical-examination`, `results-clearance`, in workflow order.
- **Sensitivity** (on the document type, M6, R3):
  - Standard: anyone who can open the request;
  - Clinical: only `medical-requests.view-clinical-documents`;
  - Clearance: `view-clearance` or `view-clinical-documents`.
  - `ClinicalAccess.CanRead` is the one place this is decided.
- **The store read** `IRequestDetailStore.IncludedAttachmentsAsync`: every included, not-deleted attachment of the request at any stage, in upload order, with stage, sensitivity and uploader. Nothing new needs to be read from the database.
- **Final documents** (`FinalDocuments.IsFinal`, R12, F4): linked to the results, or uploaded at `results-clearance`.
- **Reading a file**: `GET /{id}/documents/{attachmentId}/content?disposition=inline|attachment`. It checks decision 8 visibility and `ClinicalAccess`, and is always audited without the file name. A refused clinical read is logged as a refusal.
- **Uploading**: `POST /{id}/documents` (`medical-requests.upload-documents`), at the stage the request is in (`StageDocumentService.StageOf`). The frame's `actions` include `UploadDocument` when the viewer may upload now, and the page already has the Upload Document dialog.
- **Where documents are shown today**:
  - Overview, "Documents at this Stage" (`stageDocuments`): every stage's documents, with Final, restricted rows locked, in `DocumentTable` (Document, Status, Uploaded On, Action).
  - Request Details, "Documents": only `request-creation`, with uploader and a submission summary.
- **Tab visibility** (decision 9): everyone who can open the request sees Documents. No separate "view documents" permission.

### Dev data (read on 2026-12-16; read-only queries)

| Stage | Sensitivity | Documents | Requests |
|---|---|---|---|
| request-creation | Standard | 123 | 31 |
| medical-examination | Clinical | 4 | 4 |
| medical-examination | Clearance | 3 | 3 |
| results-clearance | Clearance | 4 | 4 |

- No `clinic-scheduling` documents exist on the dev database.
- Requests 1951 to 1954 (Completed) each have 6 or 7 documents across three stages. Id 1954 is IMC-REQ-2026-001933.
- One attachment is not included (a draft's); it is never listed.

## 2. Decisions (each with my recommendation)

### Q1: which documents are listed

**Recommendation:** every included, not-deleted document of the request, at all four stages: the same set the Overview and the content endpoint already use. Draft-only files that were never included are not listed. **Why:** one definition of "the request's documents" everywhere, and every listed row can be opened through the existing endpoint.

### Q2: how they are arranged

**Recommendation:** one table, grouped by stage in workflow order, each group with its heading and count. Only stages with documents get a group; a request with no documents shows "No documents yet." **Why:** the stage answers "where did this come from" at a glance. Showing empty groups would need a "reached or not" rule per status (cancelled and rejected requests make it messy) for little value.

### Q3: the columns

**Recommendation:** Document (name, with the document type under it and a **Final** badge when final), Uploaded By, Uploaded On, Size, and Action (View, Download).
- **No Status column.** Every listed document is "Uploaded", as decided for the Request Details tab (its Q6).
- **A restricted row** (clinical or clearance the viewer can't read) shows a lock, the document type, the stage and the upload time, and the text "Restricted". No id, file name, content type, size, uploader or Final badge, the same as the Overview and Request Details.

**Why:** the uploader and size are what this tab adds over the Overview, and the restricted row says no more than the other tabs.

### Q4: uploading from the tab

**Recommendation:** an **Upload Document** button in the panel header when the frame's `actions` include `UploadDocument`. It opens the existing dialog, and the tab reloads after an upload. No new upload rules. **Why:** this is where people look for documents, and it reuses the tested dialog and endpoint.

### Q5: delete or replace

**Recommendation:** not offered. **Why:** attachments are locked at submission, and stage uploads can't be removed ("It can’t be removed afterwards" in the upload dialog). Changing that is a records decision, not a UI one.

### Q6: Download all (zip)

**Recommendation:** postponed. **Why:** it needs a new endpoint that reads many files at once, must audit each file, and would bundle clinical files. Per-file Download already works and is audited.

### Q7: the right-hand column

**Recommendation:** one **Document Summary** card: total documents, the count per stage, how many are final, how many are restricted for this viewer ("2 you can't open"), and the last upload time. No timeline or Next Action here. **Why:** both are on the Overview, and repeating them would make this endpoint read everything the Overview reads.

### Q8: required documents for release

**Recommendation:** not in this tab now. **Why:** the Finalize dialog already shows the checklist (`FinalDocuments.Evaluate`), and showing it here needs the purpose and package requirement rows. It is listed as open work.

### Q9: a new endpoint

**Recommendation:** `GET /api/medical-requests/{id}/documents`, with `medical-requests.view`, decision 8 visibility (404 otherwise, including drafts), and the decision 7 audit (`request {id}: documents`, only without a recent view, never a file name). **Why:** the same pattern as the Overview and Request Details tabs, and the frame stays small.

### Q10: printing

**Recommendation:** Print prints the tab as shown, without the Action column. Download Summary stays on the Request Details tab only. **Why:** a document list is useful on paper; there's no second summary to produce.

### Q11: filtering and search

**Recommendation:** none for now. **Why:** the largest request on the dev database has 7 documents, and the stage groups already sort them.

## 3. Contract

### 3.1 `GET /api/medical-requests/{id}/documents`

```json
{
  "documents": [
    {
      "id": 4211,
      "fileName": "passport.pdf",
      "documentType": "Valid ID / Passport",
      "contentType": "application/pdf",
      "sizeBytes": 182044,
      "stage": "request-creation",
      "uploadedBy": "A. Reyes",
      "uploadedAt": "2026-12-14T02:10:00Z"
    },
    {
      "id": 4298,
      "fileName": "fit-to-work-certificate.pdf",
      "documentType": "Fit-to-Work Certificate",
      "contentType": "application/pdf",
      "sizeBytes": 90233,
      "stage": "results-clearance",
      "uploadedBy": "B. Santos",
      "uploadedAt": "2026-12-15T07:40:00Z",
      "final": true
    },
    {
      "documentType": "Medical Examination Report",
      "stage": "medical-examination",
      "uploadedAt": "2026-12-15T05:02:00Z",
      "restricted": true
    }
  ],
  "summary": {
    "total": 3,
    "byStage": [
      { "stage": "request-creation", "count": 1 },
      { "stage": "medical-examination", "count": 1 },
      { "stage": "results-clearance", "count": 1 }
    ],
    "final": 1,
    "restricted": 1,
    "lastUploadedAt": "2026-12-15T07:40:00Z"
  }
}
```

- `documents` are in stage order, then upload order. `byStage` lists only stages with documents, in workflow order.
- `uploadedBy` is null when that user no longer exists. `final` and `restricted` are left out when false.
- `final` counts readable rows only: a restricted row never says whether it is final, and the summary doesn't either.
- `lastUploadedAt` is null with no documents.

### 3.2 Errors

- 401 without a session; 403 without `medical-requests.view` (logged as `access.denied`).
- 404 for a draft, another client's request, or one the viewer can't open (decision 8).
- 503 when the access log can't be written (fail closed, as the other tabs).

## 4. Modules

| # | Module | Contents |
|---|---|---|
| 0 | Audit, decisions and contract | This document |
| 1 | Application | The view records and a pure builder (rows in stage order, restricted rows, Final, the summary); `IRequestDetails.GetDocumentsAsync` reusing `IncludedAttachmentsAsync` and the user names. Unit tests for the order, restricted rows (no name, size, uploader or Final), Final, and the summary counts. |
| 2 | Infrastructure | No new query is expected. A database test that the read covers all four stages and leaves out deleted and not-included files. |
| 3 | API | The endpoint with the decision 7 audit. Endpoint tests: 200, 403, 404 (draft, other client, not visible), what gets logged (never a file name), and a restricted row for a viewer without clinical access. |
| 4 | Frontend building blocks | Types, the service call, the hook, and the `documents` text block. The Request Details tab's document table becomes a shared component with optional columns (stage groups, size, Final), with no change in what Request Details shows. |
| 5 | The tab | `DocumentsTab.tsx`: the grouped table and the Document Summary (one column on narrow screens), the Upload Document button (Q4), and the print layout (Q10). |
| 6 | Verification | Automated checks, the README row, the lifecycle and detail docs, and the browser checklist. |

No migration, no new permission, no grant change and no new dependency.

## 5. Open questions

None. Open work after this feature: Download all (Q6) and the release checklist on this tab (Q8).

## 6. Built so far

### Module 1: application (2026-12-16)

- **`DocumentsTab.cs`** (new):
  - `RequestDocumentView`: a readable row has id, file name, type, content type, size, stage, uploader and upload time, and `final` when true. A restricted row has only type, stage, upload time and `restricted`; `uploadedBy` is null.
  - `DocumentStageCountView`, `DocumentSummaryView` and `DocumentsTabView` (the crew member is kept for the access log and never sent).
  - `DocumentsTabBuilder.Build`: rows in stage order (an unknown stage goes last), then upload time, then id; `ClinicalAccess.CanRead` decides restricted rows; `FinalDocuments.IsFinal` decides Final; the summary counts per stage, readable final rows, restricted rows, and the last upload time.
  - `DocumentsTabBuilder.Uploaders`: the users whose names are read.
- **`RequestDetail.cs`:** `IRequestDetails.GetDocumentsAsync`. It uses decision 8 visibility (null for drafts and requests the viewer can't open), the existing `IncludedAttachmentsAsync`, and the uploaders' names. No store change.
- **Tests:** `DocumentsTabBuilderTests`, 15 tests: the order, a readable row, unknown uploaders, Final with and without results, restricted rows for each access level, what the JSON leaves out, the summary with and without clinical access, no documents, an unknown stage, the uploaders, and the crew member.
- **Run:** Release build succeeded; 1153 unit tests passed.

### Module 2: infrastructure (2026-12-16)

- **No store change and no migration.** `IncludedAttachmentsAsync` already reads every stage, with the type's sensitivity and the uploader, and leaves out deleted and not-included files (covered by `AnExcludedOrRemovedAttachment_IsNotAnInitialDocument`).
- **Database test** `TheDocumentsTab_ReadsEveryStage_WithItsSensitivityAndUploader_OnlyInTheClient`: a submitted request's four attachments are moved to the four stages, two with a clinical and a clearance type. The read returns them in upload order with each stage, sensitivity and uploader; the builder marks the clinical and clearance ones restricted for a viewer without that access; another client's scope reads none.
- **Run:** Release build succeeded; the 17 request-detail database tests passed.

### Module 3: API (2026-12-16)

- **`RequestDetailController.Documents`:** `GET /api/medical-requests/{id}/documents`, under the controller's `medical-requests.view`. 404 when `GetDocumentsAsync` returns null (a draft, another client's request, or one the viewer can't open). Unless this user viewed the request in the last 30 minutes, it writes `medical-request.viewed` with `request {id}: documents` and the crew member as subject, before answering (fail closed). It shares the route with the existing `POST {id}/documents` upload, by verb only.
- **Endpoint tests** (`RequestDetailEndpointTests`):
  - new: every stage listed with the clinical report as a restricted row (no id, file name or size; "cxr-santos" not in the response), the summary, and one log entry `request {id}: documents` without a file name;
  - new: with `view-clinical-documents` the report is a readable row;
  - new: opening the page, then the tab, logs once;
  - `documents` added to the colleague 404, forbidden 403, draft 404 and log-failure tests.
- **Run:** Release build succeeded; the 30 request-detail endpoint tests passed.

### Module 4: frontend building blocks (2026-12-18)

- **`types/requestDetail.ts`:** `RequestDocument` (a readable row, or a restricted one with only type, stage and upload time) and `DocumentsTab`. The existing `DocumentStage` type is reused.
- **`services/requestDetailService.ts`:** `documents(id, signal)` calls `GET /{id}/documents`.
- **`detail/useRequestDetail.ts`:** `useDocumentsTab`, loaded only while the tab is open.
- **`i18n/detail.en.ts`:** a `documentsTab` block (columns, restricted row, upload, summary). Stage names reuse `overview.stageDocuments.stage`, and the Final badge reuses `overview.stageDocuments.final`.
- **`detail/DocumentRowsTable.tsx`** (new): the Request Details tab's document table as a shared component. Optional columns (number, file type, size), optional groups with a heading row each (`<tbody>` per group), a Final badge next to the name, a lock and no buttons on a restricted row, and the Action column left out of print.
- **`detail/RequestDetailsTab.tsx`:** its documents panel now uses `DocumentRowsTable` with the number and file-type columns and one group without a heading: the same table as before.
- **Run:** `tsc -b`, `npm run lint` and `npm run build` passed.

### Module 5: the tab (2026-12-18)

- **`detail/DocumentsTab.tsx`** (new):
  - the loading, not-found, forbidden and error states, as the other tabs;
  - a **Documents** panel: `DocumentRowsTable` with one group per stage that has documents ("Medical examination (1)"), and the Name, Size, Uploaded By, Upload Date and Actions columns (Q2, Q3); "No documents yet." without any;
  - an **Upload Document** button in the panel header when the frame allows `upload-document` (Q4); it opens the page's existing dialog;
  - a **Document Summary** card (Q7): total, per stage, final, restricted for you, last upload.
- **`detail/RequestDetailPage.tsx`:**
  - renders the tab when `activeTab === 'documents'`, loading it only then;
  - `reload` (after any dialog finishes, including an upload) now also refreshes the Request Details and Documents tabs. A tab that isn't open loads its new data when opened. Before this, the Request Details tab kept showing what it had loaded before an Edit or Cancel made from it.
- **`detail/RequestDetailPage.css`:** the tab reuses the Request Details grid (two columns, one below 1100 px and in print). New: the stage heading rows (a block when the table stacks), the per-stage list in the summary, and no background shading in print.
- **Print (Q10):** Print prints the tab without the Actions column and the Upload button. Download Summary stays on the Request Details tab only.
- **Run:** `tsc -b`, `npm run lint` and `npm run build` passed.

## 7. Verification (Module 6, 2026-12-18)

### Docs

- **README:** a new feature row, "Documents tab".
- **medical-request-lifecycle.md:** the tab-read audit rule now names Documents; a "Documents tab" subsection; open work: Download all (Q6) and the release checklist (Q8), and Documents removed from the remaining tabs.
- **medical-request-detail.md:** an update note under decision 9: the tab is built and follows the request's visibility.

### Automated run (2026-12-18)

- Release build (`--no-incremental`): succeeded. The warnings are the known NuGet advisories (NU1902/NU1903 on `Microsoft.Bcl.Cryptography` and `Microsoft.Extensions.Identity.Core`, repeated per project) and the existing ASP0000 in `Program.cs`; none comes from this feature.
- Tests: 1153 unit, 366 integration and 147 database, all passed.
- `has-pending-model-changes`: no changes since the last migration.
- Frontend: `tsc -b`, `npm run lint` and `npm run build` passed.

### Dev data for the checklist

Read on the dev database on 2026-12-18; the queries only read.
- **IMC-REQ-2026-001933 (id 1954):** Completed, 7 documents: request creation (Standard), medical examination (one Clinical, one Clearance) and results & clearance (Clearance).
- **IMC-REQ-2026-001928 (id 1949):** Approved, 4 request-creation documents; Upload Document should be offered.
- **IMC-REQ-2026-001221 (id 1596):** Scheduled, no documents.
- **IMC-REQ-2026-001910 (id 1924):** Pending Approval, 4 request-creation documents; used to check that the Request Details tab is unchanged.
- No dev request has a `clinic-scheduling` document.

### Browser checklist

Run in the desktop app's browser pane with the API and the app started. Sign in as the administrator unless a step says otherwise.

1. **IMC-REQ-2026-001933 → Documents.** Two columns: the Documents panel on the left, the Document Summary on the right.
2. **Groups:** three stage headings in order, "Request creation (4)", "Medical examination (2)", "Results & clearance (1)" (the counts as the data has them), each followed by its documents in upload order.
3. **Columns:** Document Name (with the type under it), Size, Uploaded By, Upload Date, Actions. No Status column. The final documents have a "Final" badge.
4. **View and Download:** View opens the preview; Download saves the file.
5. **Document Summary:** the total, the per-stage counts matching the headings, the final count, "Restricted for You" 0 for the administrator, and the last upload time.
6. **Restricted rows** (only if a user without clinical and clearance access can open the request; otherwise covered by the unit and endpoint tests): the clinical and clearance rows show a lock, "Restricted document", the type, and the upload date, with no size, uploader, Final or buttons, and the summary's "Restricted for You" counts them.
7. **IMC-REQ-2026-001928 → Documents:** the Upload Document button is in the panel header and opens the Upload Document dialog. Close it without uploading, unless you choose to upload a test file; then the new document appears under its stage without reloading the page.
8. **IMC-REQ-2026-001221 → Documents:** "No documents yet." and an empty summary ("—" for Last Upload).
9. **Narrow window:** below about 1100 px the summary moves under the panel; below about 520 px of table width each document stacks with its column names, and the stage heading sits above its documents.
10. **Print** (footer): the tab prints in one column, without the Actions column or the Upload button. Download Summary is not shown on this tab.
11. **IMC-REQ-2026-001910 → Request Details:** the documents table looks as before (#, Document Name, File Type, Uploaded By, Upload Date, Actions).
12. **Audit Log → Access log:**
    - opening the page and switching to Documents writes one "Opened a medical request" entry (`request 1954: detail`) and nothing more;
    - opening `/medical-requests/1954/documents` directly as a user who hasn't viewed it in 30 minutes writes `request 1954: documents`;
    - viewing a document writes "Viewed a request attachment" without the file name.

**Result:** the browser checklist has not been run yet.
