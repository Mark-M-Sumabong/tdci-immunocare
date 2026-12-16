# Medical Request: the Request Details tab

**Status:** Module 0 approved on 2026-12-16 with the recommended answers (Q1 to Q9). Modules 1 to 5 built on 2026-12-16 (section 6). Module 6: the automated run passed; the browser checklist (section 7) is pending.

The tab at `/medical-requests/{id}/request-details`, on the Request Full Details page (medical-request-detail.md). Today it shows the "coming soon" panel in `RequestDetailPage.tsx`. The header, summary strip, progress bar, tab bar and footer stay as they are; this feature only fills the tab's body and turns on Download Summary.

The screenshot named in the task didn't reach this audit, so the labels below come from the task's layout list. Anything that depends on the image is marked **(check against the design)**.

## 1. Audit of the repository (2026-12-16)

What exists:
- **Data:** the request (`MedicalRequest`), its crew member (`CrewMember`), deployment (`CrewDeployment` and `Vessel`), requesting unit, purpose, services, package and package inclusions, clinic, requested slot, status history, procedures (created when the clinic confirms the schedule), attachments with their uploader (`AuditableEntity.CreatedBy`) and the client.
- **Reads:** `GET /{id}` (the page frame) and `GET /{id}/overview` (the status-driven Overview, section 9 of medical-request-detail.md). Both use one store read, `RequestDetailData`, and decision 8 visibility.
- **Reusable server logic:**
  - the Overview's timeline builder (`OverviewTimelineItem`, with who did each step);
  - the next-action resolver (`RequestDetailRules` `NextActionView Resolve`);
  - the SLA calculator;
  - the document view with the clinical rule (`StageDocumentView`, M6).
- **Reusable frontend:**
  - `Panel`, `InfoCallout`, the status badge and `detailText.ts` formatting;
  - the Overview's `TimelineCard` and `NextActionCard`. These were private to `OverviewTab.tsx`; Module 4 moved them to `sharedCards.tsx` so both tabs use them. The Overview's `DocumentsCard` is a file list, not the table this tab needs, so the tab uses `useDocumentViewer` directly instead.
  - `useDocumentViewer` (opens a document through the audited content endpoint).
- **Audit:** tab reads follow decision 7. A tab endpoint writes `medical-request.viewed` ("Opened a medical request") only if this user has no such entry for this request in the last 30 minutes.
- **Footer:** Back to List and Print exist. Download Summary is already in the code, hidden behind `features.requestSummaryPdf` (off), from decision 6.
- **No schema change is needed.** Everything shown comes from data that exists.

### 1.1 Every field in the layout

"Frame" means the field is already in `GET /{id}`; "Overview" means the Overview tab shows it at some status. "Missing" means no column holds it.

**1. Request Profile**

| Field | Source | In the API | Overview shows it | Decision |
|---|---|---|---|---|
| Request ID (IMC-REQ, copyable) | `SubmissionNumber` | Frame | Yes (Creation Details) | Show |
| Request type | `RequestType` (+ other text) | Overview | Yes | Show |
| Service / type | `Services` | Frame (`servicePurpose.services`) | Summary strip | Show |
| Purpose | `PurposeId` → purpose name | Frame | Yes | Show |
| Status | `Stage` | Frame | Header badge | Show |
| Requested on | `RequestedAt` | Frame | Yes | Show |
| Requested by (unit) | `RequestingUnitId` → unit name | Overview | Yes | Show |
| Priority | `Priority` | Overview | Yes | Show |
| Target completion | `TargetCompletionDate` (+ working days) | Frame | Summary strip | Show |
| SLA status | SLA calculator | Frame | Summary strip, SLA card | Show |

**2. Crew & Employment Details**

| Field | Source | In the API | Overview shows it | Decision |
|---|---|---|---|---|
| Crew name, crew ID | `CrewMember` | Frame | Summary strip | Show |
| Position / rank | `CrewDeployment.Position` if deployed, otherwise `CrewMember.Position` | Frame (crew position only) | Summary strip | Show (Q3) |
| Department | Missing | — | No | **Hide** |
| Nationality | Missing | — | No | **Hide** |
| Employment type | Missing | — | No | **Hide** |
| Manning agency / company | `Client.Name` | No | No | Show as "Company" (Q4) |
| Vessel | `CrewDeployment` → `Vessel.Name` | Frame | Yes | Show |
| Deployment date and sign-on date | `CrewDeployment.JoiningDate`: one date | Frame | No | Show once, as "Joining (sign-on) date" (Q3) |
| Deployment status | `CrewDeployment.Status` | No | No | Show (Planned, Onboard, Completed or Cancelled) |
| Contract duration | Missing | — | No | **Hide** |
| Employment status | `CrewMember.IsActive` | Frame (`crew.employment`) | Summary strip | Show |

**3. Medical Requirement Details**

| Field | Source | In the API | Overview shows it | Decision |
|---|---|---|---|---|
| Examination type | `Package.Name`, or the purpose without a package | Overview (`requestedSchedule.packageName`, Approved only) | Approved only | Show |
| Medical services required | `Services` (+ other text) | Frame | Summary strip | Show |
| Required components (check marks) | Before scheduling: the package's inclusions. From scheduling on: the request's own procedures | Overview from Scheduled on (`scheduledProcedures`) | From Scheduled on | Show names only (Q5) |
| Pre-work criteria | Missing | — | No | **Hide** |

**4. Scheduling / Clinic Preference**

| Field | Source | In the API | Overview shows it | Decision |
|---|---|---|---|---|
| Clinic preference | `ClinicId` → name and city | Overview (Approved on) | Yes | Show |
| Schedule preference (date) | `AppointmentDate` | Frame (`expectedOn`) | Yes | Show |
| Preferred time | `AppointmentStartTime` on the clinic's clock | Overview (Approved on) | Yes | Show |
| Examination mode | Missing (every examination is at the clinic) | — | No | **Hide** |
| Special instructions | `Remarks` | No (only the creator's Edit read) | No | Show as "Remarks" (Q2) |
| Info callout | Built from the status and the confirmation | — | — | Show (section 3.2) |

**5. Supporting Documents & Submission Info**

| Field | Source | In the API | Overview shows it | Decision |
|---|---|---|---|---|
| #, document name, file type | Included attachments of the Request Creation stage | Overview (`initialDocuments`) | Pending Approval | Show |
| Uploaded by | `CreatedBy` → display name | No | No | Show |
| Upload date | `CreatedAt` | Overview (`stageDocuments`) | Approved on | Show |
| Status | Missing (nothing records a document check) | — | No | **Hide** (Q6) |
| Submitted by | `SubmittedBy` → display name | No | No | Show |
| Submitted on | `RequestedAt` | Frame | Yes | Show |
| Total documents | Count of the listed documents | — | — | Show |

**6 and 7, the right column**

| Field | Source | Overview shows it | Decision |
|---|---|---|---|
| Request Timeline (Workflow): steps, dates, who | The Overview's timeline builder | Yes | Reuse; nothing new |
| Next Action | The next-action resolver | Yes | Reuse; nothing new |

## 2. Decisions (each with my recommendation)

### Q1: the fields with no data (department, nationality, employment type, contract duration, examination mode, pre-work criteria)

**Recommendation: hide them.** No table holds them. Adding them would need a crew master-data source (HR or a manning system) and a decision about who maintains them. Showing an empty "—" for six fields on every request would look broken, not pending. They come back with a crew master-data feature, which is the right place to decide their source.

### Q2: show Remarks to everyone who can open the request

**Recommendation: show them, as "Remarks", to everyone who can open the request (decision 8).** The field's placeholder is "Anything the medical team should know", so it is written for the approvers and the medical team. The Edit dialog already tells the creator "Approvers see the new details", which today isn't true. Remarks never go in logs or outbox messages, as now.

### Q3: position and dates from the deployment

**Recommendation:**
- **Position / rank:** the deployment's position when the request has a deployment (that is the rank on that vessel), otherwise the crew member's position.
- **Deployment date and sign-on date:** show one date, labelled "Joining (sign-on) date". The data has only `JoiningDate`, and showing it under two labels would suggest two facts.
- **Deployment status** (Planned, Onboard, Completed or Cancelled) is shown next to it, since it is stored and helps the reader.

### Q4: manning agency / company

**Recommendation: show the client's name as "Company".** Every request belongs to one client, and the client is the employer or manning company in this model. "Manning agency" as a separate party doesn't exist in the data, so the label stays "Company". **(Check against the design.)**

### Q5: required components and their check marks

**Recommendation:**
- **Before the clinic confirms the schedule:** the package's inclusions (deliverables such as the certificate left out, as procedures do), with the note "From the package. The clinic confirms the final list."
- **From Scheduled on:** the request's own procedures, which the clinic confirmed.
- Conditional components show "(if required)".
- **The check mark means "included in the request", not "done".** Procedure status and results stay on the Overview's examination cards, under their own rules. This keeps this tab free of clinical progress and results.
- Without a package: services only, and the list says "No package: the clinic sets the components."

### Q6: the documents' Status column

**Recommendation: hide it.** No data records a document check or verification, and inventing "Verified" or "Pending" would be false. The table lists the documents attached at submission (the Request Creation stage). Later uploads belong to the Documents tab. A clinical document the viewer can't read is listed as "Restricted document" with its type only, as on the Overview (M6).

### Q7: Download Summary (PDF)

**Recommendation: print-to-PDF, with no new dependency (your default).**
- Download Summary shows only on the Request Details tab, which is the request's summary.
- It opens the browser's print dialog with this tab's print layout; the button's hint says "Choose Save as PDF".
- Print stays as it is (it prints whichever tab is open).
- `features.requestSummaryPdf` is removed, since the button now works. A server-side PDF (decision 6) stays postponed; it would need a library (PDFsharp/MigraDoc, or QuestPDF with its licence limit) and a template the business signs off.

### Q8: a new endpoint, not a bigger page frame

**Recommendation: a new `GET /api/medical-requests/{id}/request-details`.** The frame is read on every tab; adding this tab's data there would load it everywhere. A tab endpoint matches the Overview, reuses the same store read (`RequestDetailData`, extended), and is audited by decision 7.

### Q9: what Next Action and the timeline show

**Recommendation: exactly what the Overview shows, from the same builders**: the same keys, parameters and "your turn" rule. For example, Pending Approval shows "Approval Required", awaiting approval by the approver roles (Medical Officer today). The text "HR Manager" in the design isn't a role in the data. **(Check against the design.)**

## 3. Contract

### 3.1 `GET /api/medical-requests/{id}/request-details`

- Needs `medical-requests.view` and decision 8 visibility. Answers 404 for a draft, another client's request, an unknown id, or a request the viewer can't open; 403 (audited `access.denied`) without the permission.
- Audited by decision 7: `medical-request.viewed` with the crew member as subject and the detail `request {id}: request-details`, unless this user opened this request in the last 30 minutes.
- No result, result status, restriction, clearance or procedure status is in the response. Documents are metadata only, and open through the existing `GET /{id}/documents/{attachmentId}/content`.

```json
{
  "profile": {
    "requestNumber": "IMC-REQ-2026-001910",
    "requestType": { "kind": "MedicalService", "otherText": null },
    "services": ["PEME"],
    "purpose": "PEME (Pre-Employment Medical Examination)",
    "status": "PendingApproval",
    "requestedAt": "2026-12-07T10:11:00Z",
    "requestedBy": "HR – Manning & Deployment",
    "priority": "Urgent",
    "targetCompletion": { "date": "2026-12-28", "workingDays": 14 },
    "slaStatus": "NotStarted"
  },
  "crew": {
    "displayName": "Aquino, Alvin", "employeeNumber": "CRW-00815",
    "position": "Oiler", "company": "Demo Maritime Services (fictional)", "employment": "Active",
    "deployment": { "vesselName": "MV Ocean Star", "joiningDate": "2026-12-20", "status": "Planned" }
  },
  "requirement": {
    "examinationType": "PEME Standard Package",
    "services": ["PEME"],
    "components": [
      { "name": "Physical examination", "conditional": false },
      { "name": "Drug test", "conditional": true }
    ],
    "componentsSource": "package"
  },
  "scheduling": {
    "clinic": { "name": "MetroHealth Diagnostic Center", "city": "Makati" },
    "date": "2026-12-08", "startTime": "07:00", "timeZoneId": "Asia/Manila",
    "remarks": "E2E test draft (Step 5) Browser check 14 Dec.",
    "callout": { "key": "awaiting-confirmation", "params": {} }
  },
  "documents": [
    { "id": 77, "fileName": "Crew Information Sheet.pdf", "documentType": "Crew Information Sheet", "contentType": "application/pdf", "uploadedBy": "Mark Marionne Sumabong", "uploadedAt": "2026-12-07T10:05:00Z" }
  ],
  "submission": { "submittedBy": "Mark Marionne Sumabong", "submittedAt": "2026-12-07T10:11:00Z", "totalDocuments": 1 },
  "timeline": [ { "key": "created", "state": "completed", "at": "2026-12-07T10:11:00Z", "expectedOn": null, "by": "HR – Manning & Deployment" } ],
  "nextAction": { "key": "approval-required", "params": { "approverRoles": ["Medical Officer"] }, "yourTurn": false }
}
```

Field notes:
- **`crew.deployment`:** null without a deployment. `status` is the stored `DeploymentStatus`.
- **`crew.position`:** Q3.
- **`requirement.componentsSource`:** `package` (before Scheduled), `procedures` (from Scheduled on) or `none` (no package).
- **`scheduling`:** `clinic`, `date` and `startTime` are null when none was chosen. `remarks` is null when empty.
- **`scheduling.callout.key`:**
  - `awaiting-confirmation`: before the clinic confirms;
  - `confirmed`: with `referenceNumber` and `confirmedAt`;
  - `closed`: Rejected or Cancelled.
- **`documents`:** the included Request Creation attachments, in upload order. A clinical one the viewer can't read keeps only `documentType`, `uploadedAt` and `"restricted": true` (no id, name, type of content or uploader). `uploadedBy` is null when that user no longer exists.
- **`timeline` and `nextAction`:** the Overview's own data (Q9).

### 3.2 Errors

- `401`: not signed in.
- `403 access.denied` (audited): signed in without `medical-requests.view`.
- `404`: a draft, outside the client, not visible under decision 8, or an unknown id.

## 4. Modules

| # | Module | Contents |
|---|---|---|
| 0 | Audit, decisions and contract | This document |
| 1 | Application | The view records and a pure builder from `RequestDetailData` (profile, crew, requirement, scheduling with its callout, documents, submission), reusing the timeline and next-action builders; `IRequestDetails.GetRequestDetailsAsync`. Unit tests for each part, the restricted document and the three component sources. |
| 2 | Infrastructure | The store read extended with what's new (deployment position and status, client name, package inclusions, remarks, uploader and submitter names), untracked, with the decision 8 filter. A database test for the read. |
| 3 | API | The endpoint with decision 7 audit. Endpoint tests: 200, 403, 404 (draft, other client, not visible) and what gets logged (and what doesn't: no file name or remarks). |
| 4 | Frontend building blocks | Types, the service call, the `requestDetails` block in `detail.en.ts`, and the Overview's timeline and next-action cards moved to a shared file with no change in what they show. |
| 5 | The tab | `RequestDetailsTab.tsx`: two columns (five panels left; timeline and next action right), one column on narrow screens, the print layout, and Download Summary (Q7). |
| 6 | Verification | Automated checks, the README row, the lifecycle and detail docs, and the browser checklist. |

No migration, no new permission, no grant change and no new dependency.

## 5. Open questions

None. Q1 to Q9 were approved as recommended on 2026-12-16.

## 6. Built so far

### Module 1: application (2026-12-16)

- **`RequestDetailsTab.cs`:**
  - the view records of section 3.1;
  - `RequestDetailsExtras` (company, remarks, deployment position and status, package components);
  - `RequestDetailsTabBuilder`, which is pure. It builds the five left panels from `RequestDetailData` and the extras, and takes the timeline and next action from the Overview's builders (Q9).
- **Shared with the Overview, no change in behaviour:**
  - the Next Action is now `OverviewBuilder.NextAction(facts)`, and the Overview calls it too;
  - `OverviewBuilder.StartTime` is public;
  - the service's list of users to name is one method (`ActorIds`).
- **`RequestDocumentData`** has an optional `UploadedBy`.
- **Interfaces:**
  - `IRequestDetailStore` has `RequestDetailsExtrasAsync`;
  - `IRequestDetails` has `GetRequestDetailsAsync`. It answers null (404) for a draft or a request the store doesn't return, and names the submitter and the submission's uploaders besides the Overview's users.
- The database store's `RequestDetailsExtrasAsync` threw `NotImplementedException` until Module 2.
- **Checks:** 18 builder unit tests and 1 service test, plus the draft and not-found checks extended to the tab. They cover:
  - each panel;
  - the three component sources, and no procedure status in the JSON;
  - the three callouts;
  - the restricted clinical document;
  - users who no longer exist;
  - the Overview's timeline and next action;
  - no result, clearance or restriction property anywhere in the response.

  All pass: 1138 unit and 360 integration tests. The Overview regression baseline is unchanged. The database tests weren't run, because nothing in the database read changed yet.

### Module 2: infrastructure (2026-12-16)

- **`RequestDetailStore.RequestDetailsExtrasAsync`:** two untracked queries. The query filter scopes every table to the client, and the request is one `FindAsync` already returned, so decision 8 has been applied.
  - The first query reads the request's remarks and package, the client's name, and the deployment's position and status.
  - The second reads the package's inclusions without deliverables, ordered by sort order then id (Q5). It only runs when the request has a package.
- **`IncludedAttachmentsAsync`** now also reads who uploaded each document (`CreatedBy`).
- **No migration:** there's no model change, and `has-pending-model-changes` confirms it.
- **Checks:** 1 database test, which submits a real request and checks:
  - the company is the client's name;
  - a request with no deployment and no remarks reads none;
  - the components match the package's non-deliverable inclusions in order;
  - every document's uploader is the submitter;
  - after a planned deployment and remarks are set, the read returns them with the deployment's position and Planned.

  All pass: 1138 unit and 146 database tests. The test PostgreSQL was recreated because a temp cleanup had damaged its data folder.

### Module 3: API (2026-12-16)

- **`GET /api/medical-requests/{id}/request-details`** in `RequestDetailController`:
  - it needs `medical-requests.view` (the controller's filter);
  - it answers 404 when the service returns nothing (a draft, another client's request, an unknown id, or one decision 8 hides);
  - it writes `medical-request.viewed` with the detail `request {id}: request-details` unless this user viewed the request in the last 30 minutes (decision 7). Nothing else is logged, because the tab has no clinical results.
  - The log entry carries the crew member as subject, never a file name or the remarks.
- **Checks:** 3 new endpoint tests, and the existing 403, 404, draft and failed-log tests now include the new endpoint. They cover:
  - every panel of the response over HTTP, and the single log entry with what it doesn't contain;
  - opening the page and then the tab, which writes one entry only;
  - a checked-in request, which lists only the submission documents (the clinical report from the examination stage is absent, even by name) and the procedures as name and conditional only;
  - when the log can't be written, the tab answers 500 with no personal data.

  All pass: 363 integration tests.

### Module 4: frontend building blocks (2026-12-16)

- **Types** (`types/requestDetail.ts`): `RequestDetailsTab` and its parts, including `SubmittedDocument` as a readable or restricted variant, `RequestComponent`, `ComponentsSource`, `SchedulingCalloutKey` and `DeploymentStatus`.
- **Service:** `requestDetails(id)` calls `GET /{id}/request-details`.
- **Hook:** `useRequestDetailsTab(id, enabled)`, beside `useRequestOverview`. It loads only while the tab is open.
- **Text:** the `requestDetails` block in `detail.en.ts` (five panels, the callouts, the component sources and the documents table), plus `footer.downloadSummaryHint`.
- **Shared cards:** `detail/sharedCards.tsx` holds `Moment`, `TimelineCard` and `NextActionCard`, moved from `OverviewTab.tsx` without changes. The only change is that `NextActionCard` declares its own props instead of picking them from the Overview's. The Overview imports them from there.
- **Checks:** the frontend type check, lint and build pass; the chunk-size warning was already there. There is no frontend test framework, so the Overview's look is checked in the browser in Module 6.

### Module 5: the tab (2026-12-16)

- **`detail/RequestDetailsTab.tsx`:** loading, not found, forbidden and error states, as the Overview has them. Two columns:
  - **left:** Request Profile, Crew & Employment Details, Medical Requirement Details, Scheduling / Clinic Preference, and Supporting Documents & Submission Info;
  - **right:** the shared `TimelineCard` and `NextActionCard`.
- **Request Profile and Crew & Employment Details** are key-value cards with two columns of rows. The request ID uses `CopyableValue`, as in the header.
- **Required components** are a list with a check mark that means "included" (Q5), with a visually hidden "(Included)", "(if required)" for conditional ones, and the source note.
- **The scheduling callout:**
  - before confirmation: "The clinic confirms the final schedule after approval";
  - once confirmed: the confirmation time and reference;
  - for a closed request: "The schedule no longer applies".
- **The documents** are a real table with the document table's styles: #, Document Name (and type), File Type, Uploaded By, Upload Date, and View / Download. There's no Status column (Q6).
  - A restricted document shows a lock, "Restricted document", its type and no actions.
  - View and Download use `useDocumentViewer`, which now takes only a document's id, name and type (`ViewableDocument`).
- **Layout:** one column below 1100 px; the key-value rows in one column below 760 px. In print, one column, cards not split across pages, and no action column.
- **Footer:** Download Summary (PDF) shows only on this tab. It opens the print dialog, with the hint "Opens the print dialog. Choose Save as PDF." as its description (Q7). `config/features.ts` and its only flag, `requestSummaryPdf`, are removed.
- **Checks:** the frontend type check, lint and build pass. **Not yet seen in a browser:** this session had no browser pane, so the look, the narrow layout and print are in the Module 6 checklist.

## 7. Verification (Module 6, 2026-12-16)

### Docs

- **README:** a new feature row, "Request Details tab".
- **medical-request-lifecycle.md:**
  - the tab-read audit rule;
  - a "Request Details tab" subsection (one layout, Standard data only, print-to-PDF);
  - open work: the remaining tabs, the server-side PDF, and the crew master data hidden by Q1.
- **medical-request-detail.md:** an update note under decision 6: Download Summary prints through the browser, and the flag is gone.

### Automated run (2026-12-16)

- Release build (`--no-incremental`): succeeded. The 9 warnings are NuGet advisories (NU1902/NU1903 on `Microsoft.Bcl.Cryptography` and `Microsoft.Extensions.Identity.Core`), not from this feature.
- Tests: 1138 unit, 363 integration and 146 database, all passed.
- `has-pending-model-changes`: no changes since the last migration.
- Frontend: `tsc -b`, `npm run lint` and `npm run build` passed.

### Dev data for the checklist

These were read on the dev database on 2026-12-16; the queries only read.
- **IMC-REQ-2026-001910 (id 1924):** Pending Approval, created by the administrator, with a package and remarks ("E2E test draft (Step 5) Browser check 14 Dec."), 4 documents attached at submission, no deployment and no procedures.
- **IMC-REQ-2026-001911 (id 1927):** Cancelled, created by the administrator, with a package and 4 documents.
- **IMC-REQ-2026-001933 (id 1954):** Completed, created by the administrator, with 7 procedures and a confirmed schedule.
- **No submitted request has a deployment, and no request has a clinical document attached at submission.** The browser will show "No deployment" and can't show the restricted row. Both are covered by the unit and endpoint tests.

### Browser checklist

Run in the desktop app's browser pane with the API and the app started. Sign in as the administrator unless a step says otherwise.

1. **Open IMC-REQ-2026-001910 → Request Details.** Two columns. Five panels on the left; Request Timeline and Next Action on the right.
2. **Request Profile:**
   - the request ID copies;
   - Medical Service, PEME, the purpose, Pending Approval, the requesting unit, Urgent;
   - the target date with its working days;
   - SLA "Not Started".
3. **Crew & Employment:**
   - Aquino, Alvin, CRW-00815, Oiler;
   - Company "Demo Maritime Services (fictional)";
   - Vessel "No deployment", with the joining date and deployment status as "—";
   - Employment "Active".
4. **Medical Requirement:** the package's name as the examination type, its components with check marks and "(if required)" where it applies, and the note "From the package. The clinic confirms the final list."
5. **Scheduling:** the clinic and city, the date and time, the remarks, and the callout "This is the requested slot…".
6. **Documents:**
   - 4 rows (#, name with its type, PDF, Mark Marionne Sumabong, the upload time) and the Submission Summary (4 documents);
   - View opens the preview, and Download saves the file;
   - no Status column.
7. **Next Action:**
   - the creator sees "Approval Required" with no Approve button;
   - switching to Overview shows the same timeline and Next Action as before this feature.
8. **Download Summary (PDF):**
   - it shows only on this tab;
   - it opens the print dialog; the preview is one column with no View/Download column and no cards cut across pages;
   - Print still prints whichever tab is open.
9. **Narrow window:** below about 1100 px the right column moves under the panels; below 760 px the key-value rows are one column.
10. **IMC-REQ-2026-001933:**
    - the components come from the procedures, with the note "As confirmed by the clinic." and no status shown;
    - the callout gives the confirmation time and reference.
11. **IMC-REQ-2026-001911:** SLA "Not Applicable", the callout "This request is closed…", and Next Action "Request Cancelled".
12. **Test Medical Officer** (sign out and in), on IMC-REQ-2026-001910 → Request Details: Next Action shows Approve and Reject, and nothing else differs.
13. **Audit Log → Access log:**
    - opening the page writes "Opened a medical request" with `request 1924: detail` once, and switching to Request Details adds nothing;
    - opening `/medical-requests/1924/request-details` directly as a user who hasn't viewed it in 30 minutes writes `request 1924: request-details`;
    - viewing a document writes "Viewed a request attachment" without the file name.

**Result:** the browser checklist has not been run yet.
