# Create Medical Request, Module 5 — Wizard skeleton

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend: the Create Request page with its five steps (placeholders), the shared form, the API services and their mocks |
| **Depends on** | [Module 4](medical-request-04-shared-components.md) (wizard and form components), Module 3 (the API, in [medical-request-draft.md](../architecture/medical-request-draft.md)) |
| **Next module** | 6: Step 1 form, Request Summary and AI Assist |

## 1. What you see

**Medical Requests → Create Request** now opens the Create Medical Request page instead of "coming soon":

- **Left: the wizard card.** It has:
  - the stepper (Request Details, Service & Coverage, Clinic & Schedule, Review & Attach, Submit);
  - "Step 1 of 5" with a progress bar;
  - the current step;
  - the footer: Cancel, Back, Save as Draft, and Next or Submit Request.
- **Right: Request Summary** (request number once saved, status, crew) and **AI Assist** (empty state).

You can move through all five steps with Next and Back, and jump back to any step you've reached from the stepper. Every step is still a placeholder: Step 1's form, Save as Draft and the panels' content arrive in Module 6. Save as Draft and Submit Request are disabled until then.

**Who can open it:** users with both `medical-requests.view` and `medical-requests.create` (Administrator, Medical Officer, Crewing Officer). The menu already shows the item only to them, and `App` refuses the page to anyone else ("no access"). The API checks the same permissions (Module 3).

**Cancel** goes to the user's start page until My Requests exists.

## 2. Structure

```
features/medical-requests/
  types/medicalRequest.ts          the API contract as TypeScript types, field keys and limits
  services/
    http.ts                        requestJson(): token, timeout, problem details → ApiProblem
    crewService.ts, lookupService.ts, recommendationService.ts, draftService.ts
                                   one interface + one real implementation each
    index.ts                       MedicalRequestServices (all four) and apiServices
    mockServices.ts                in-memory implementations with fictional data, for tests and previews
  create/
    CreateMedicalRequestPage.tsx   composition only: header, wizard, right rail, one shared form
    wizard/
      wizardConfig.ts              the list of steps: the only file to edit to add, remove or reorder a step
      useMedicalRequestWizard.ts   current step, furthest step reached, next/back/goTo
      MedicalRequestWizard.tsx     the wizard card (stepper, progress, step, footer)
      formModel.ts                 Step 1 values, the empty form, toDraftInput(), DraftIdentity
      MedicalRequestFormContext.ts the shared form's type and useMedicalRequestForm()
      MedicalRequestFormProvider.tsx holds the form for the whole page
    steps/
      StepSection.tsx              a step's frame (section + heading)
      StepPlaceholder.tsx          "not built yet" for Steps 2–5
      RequestDetailsStep/, ServiceCoverageStep/, ClinicScheduleStep/, ReviewAttachStep/, SubmitStep/
    panels/
      RequestSummaryPanel.tsx, AiAssistPanel.tsx
```

The spec's `MedicalRequestFormContext.tsx` is split into a `.ts` file (context and hook) and a `.tsx` provider, because the React Fast Refresh lint rule doesn't allow a file to export both components and other values.

### 2.1 Services

- Each service is an interface with a real implementation on `/api/medical-requests`. The page takes an optional `services` prop (default: the real API), so tests and previews can pass `mockServices()`.
- **Every failure is an `ApiProblem`** with a `kind` the screen can act on:
  - `validation`: a 400, with `fieldErrors` by field key;
  - `forbidden`: a 403;
  - `not-found`: a 404;
  - `conflict`: a 409, with `conflictCode` `stale-version` or `not-a-draft`;
  - `unavailable`: anything else.
- Requests time out after 15 seconds, and go through `apiFetch`, which handles the access token and session expiry.
- **The mocks behave like the API where it matters:**
  - request numbers `MR-2026-000001`, …;
  - the version goes up on every save;
  - a save with an old version is refused with `stale-version`;
  - an unknown draft or crew member gives `not-found`.

### 2.2 The form

The provider holds Step 1's values (`RequestDetailsValues`), field errors, whether anything changed since the last save (`dirty`), and the saved draft (`id`, request number, status, `version`). Values survive moving between steps. Changing a field clears its old error. `toDraftInput()` turns the values into the API body: text is trimmed, empty text becomes null, and the "Other" text is sent only with request type Other.

### 2.3 Accessibility

- After Next, Back or a stepper click, keyboard focus moves to the new step's heading, so screen readers announce the step.
- The right rail is an `<aside>` with its own name. The rest comes from the Module 4 components.

## 3. Verification

- `npm run lint`, the type check and `npm run build` pass.
- **Not yet checked in a browser:** the browser tools weren't available while this module was built, and the page needs a signed-in session. To check it, sign in as an Administrator, Medical Officer or Crewing Officer and open Medical Requests → Create Request:
  - Next and Back move through the five steps.
  - The stepper marks finished steps and lets you click back to them, but not forward.
  - With the keyboard only, Tab reaches the stepper buttons and the footer, and focus lands on the step heading after each move.
  - At 1100 px and narrower, the right rail moves under the wizard. At 720 px and narrower, the stepper shows only the current step's label.
  - A Viewer doesn't see the menu item.

## 4. Open points

- **Reopening a draft** (`medical-requests/create?draft={id}` in the contract) comes in Module 6, together with saving. The app has no URL router (pages are chosen by menu key), so the draft id will be read from the address when the page opens.
- **Texts are English for now.** They move to i18next keys under `medicalRequests.create.*` in Module 6, as the spec asks.
- **Leaving with unsaved changes** (Cancel or the menu) doesn't warn yet. That comes with saving in Module 6.
