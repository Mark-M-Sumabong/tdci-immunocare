# Create Medical Request, Module 6 — Step 1 form, Request Summary and AI Assist

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend: the Request Details form, Save as Draft and Next against the real draft API, reopening a draft from the address, the Request Summary and AI Assist panels, i18next texts |
| **Depends on** | [Module 5](medical-request-05-wizard-skeleton.md) (wizard, form, services), [Module 4](medical-request-04-shared-components.md) (components), Module 3 (the API, in [medical-request-draft.md](../architecture/medical-request-draft.md)) |
| **Next module** | 7: full verification, end-to-end check, final report |

## 1. What you see

**Step 1, Request Details**, is now a working form:

| Field | Control | Notes |
|---|---|---|
| Request type | Four cards: Medical Service, Follow-up, Additional Test, Other | Other shows a text box (required, up to 200 characters) |
| Crew member | Search box (server-side, 20 per page, "Show more results") | Shows name, employee number and position. Choosing another crew member clears the assignment |
| Purpose | Select | Active purposes of the client |
| Deployment / assignment | Select, optional | Disabled until a crew member is chosen; lists their Planned and Onboard assignments, e.g. "MV Ocean Star / Joining – Mar 15, 2026" |
| Priority | Pills: Standard, Urgent, Critical | Standard by default |
| Requested by | Select | Active requesting units |
| Target completion date | Date | Not before today |
| Remarks | Text area with counter | Optional, up to 500 characters |

**Footer:**
- **Save as Draft** checks the form, then creates the draft (first save) or updates it. The status line shows "Draft MR-2026-000123 saved at 2:41 PM", or "Unsaved changes" after further edits.
- **Next** saves the same way and moves to Step 2 only when the save worked.
- **Cancel** asks "Leave without saving?" when there are unsaved changes. The browser also warns before closing or reloading the tab.

**Right rail:**
- **Request Summary** fills in as you choose: request number (or "Assigned when saved"), status (New or Draft), request type, crew member, purpose, assignment, priority, requested by, target date.
- **AI Assist – ImmunoCare** loads recommendations once both a crew member and a purpose are chosen. It shows the basis, the items, and "View Recommended Package" (disabled, with a note, because packages arrive with Step 2). Its states: choose crew and purpose / loading / no recommendations / could not load.

**Reopening a draft:** after the first save the address becomes `…/?draft=1012`. Reloading the page, or opening that link, goes straight to Create Request and loads the draft. The app has no URL router, so `App` reads the parameter when it starts, and only if the user may open Create Request.

## 2. Structure

New and changed files (all under `frontend/src/`):

```
i18n/i18n.ts                          i18next instance, initialised synchronously; t() and hasText()
components/form/
  SelectField.tsx                     native select with label, hint, error, required marker
  TextField.tsx                       text / date / email / tel / search input, same frame
features/medical-requests/
  i18n/en.ts                          English seeds for medicalRequests.create.*
  services/http.ts                    + describeProblem(): an error as one sentence
  create/
    CreateMedicalRequestPage.tsx      reads ?draft=, decides canSave from the session
    draftUrl.ts                       read/write the draft parameter (history.replaceState)
    format.ts                         formatDate(), formatDeployment()
    wizard/
      MedicalRequestFormContext.ts    + lookups (purposes, units, deployments) and today
      MedicalRequestFormProvider.tsx  loads the lookups; deployments per crew member
      useDraftSaving.ts               save, reload, problems; valuesFromDraft()
      MedicalRequestWizard.tsx        problem banner, save/next wiring, leave dialog
      wizardConfig.ts                 + textKey and savesDraft per step
    steps/RequestDetailsStep/
      RequestDetailsStep.tsx, .css    the two-column form
      requestDetailsSchema.ts         client validation (same rules as the API), focusFirstError()
      fields/                         RequestTypeField, CrewMemberField, PurposeField, DeploymentField,
                                      PriorityField, RequestingUnitField, TargetDateField, RemarksField
    panels/RequestSummaryPanel.tsx, AiAssistPanel.tsx
App.tsx                               opens Create Request when the address has ?draft=
```

Each field component owns its label, its rules' messages, its ids and ARIA wiring, and reads and writes the shared form through `useMedicalRequestForm()`. The step only lays them out.

### 2.1 Validation

`requestDetailsSchema.ts` repeats the API's rules (section 5 of the contract) with the same messages, so most mistakes are caught before a request is sent. The server stays authoritative: its 400 `errors` are keyed by the same field names and land on the same fields. Either way:

- every field with an error shows it under the control (`aria-invalid`, `aria-describedby`);
- the banner says "Check the 3 highlighted fields before saving.";
- keyboard focus moves to the first field with an error, in screen order;
- changing a field clears its error.

### 2.2 Saving and conflicts

| API answer | What the user sees |
|---|---|
| 200/201 | Status line "Draft … saved at …"; the draft id goes into the address |
| 400 | Errors on their fields (as above) |
| 409 `stale-version` | Amber banner: changed elsewhere, with **Reload** (loads the latest version, dropping the unsaved changes here) |
| 409 `not-a-draft` | Banner: already submitted, can't be changed as a draft |
| 404 | Banner: draft not available (removed, or another user's) |
| 403 | Banner: role doesn't allow creating requests; Save as Draft is hidden and Next is disabled |
| Anything else | Banner with the reason, which can be dismissed |

While a save or load runs, every footer button and the stepper are locked, so a double click can't send two saves.

### 2.3 Permissions

- The page is reachable only with `medical-requests.view` and `medical-requests.create` (Module 5).
- Without `medical-requests.create` in the session, Save as Draft is hidden and Next on Step 1 is disabled. Moving past Step 1 needs a saved draft. The same happens if the API answers 403 mid-session (for example, a role removed after sign-in).

### 2.4 Texts

All texts on this page are i18next keys under `medicalRequests.create.*`, seeded in English in `features/medical-requests/i18n/en.ts`. Plurals use i18next's `_one` / `_other` suffixes. Only `i18next` was added (exact version 27.2.11); `react-i18next` isn't needed while there is one language and no language switch. `t()` can be imported anywhere, including outside components.

## 3. Verification

- `npm run lint`, the type check and `npm run build` pass.
- The local API (`https://localhost:7396`) answers the medical-request endpoints, and refuses them without a token (401).
- **Not yet checked in a browser:** signing in needs the user's password, so the end-to-end flow still has to be clicked through. Sign in as an Administrator, Medical Officer or Crewing Officer and open Medical Requests → Create Request:
  1. Click **Next** on the empty form: five fields show errors (Priority already has Standard) and focus lands on Request type.
  2. Search a crew member (type part of a name), choose one; the assignment list fills. Choose purpose, unit and a date. AI Assist shows recommendations.
  3. **Save as Draft**: the status line shows the request number; the address gets `?draft=…`; the summary shows the number and "Draft".
  4. Reload the page: the same draft opens with the same values.
  5. Open the same link in a second tab, save there, then save in the first tab: the stale-version banner appears; **Reload** shows the second tab's values.
  6. **Next**: Step 2 (placeholder) opens; Back returns with the values intact.
  7. Change a field, click **Cancel**: the leave dialog appears.
  8. With the keyboard only, every control is reachable and its label and error are read out.

## 4. Open points and known limits

- **Partial drafts are not possible.** Save as Draft needs every required field, as the contract decided (section 7.1).
- **A reopened draft whose assignment is no longer Planned or Onboard**, or whose purpose or unit has since been deactivated, keeps its stored value but the select and the summary can't show its name (the lookups list only active items). Saving it again is then refused by the API with the matching field error.
- **A draft link that fails to load** (404) leaves an empty form; saving it creates a new draft.
- **"Today" is the browser's date.** Near midnight the server's (client's) today may differ; the server decides.
- **Leaving through the sidebar menu** with unsaved changes isn't asked about yet; only Cancel and closing or reloading the tab are.
- **AI Assist** shows the API's English text (see the contract, section 4). TODO(recommendations): the API's rules per purpose are fixed for now.
- **Steps 2–5** are still placeholders; Submit Request stays disabled.
