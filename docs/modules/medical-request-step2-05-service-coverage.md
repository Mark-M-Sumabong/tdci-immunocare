# Create Medical Request, Step 2 Module 5 — Service & Coverage screen

| | |
|---|---|
| **Status** | Committed (a9cc197) |
| **Contract** | [medical-request-draft.md, section 11](../architecture/medical-request-draft.md#11-step-2-service--coverage) |
| **Builds on** | Step 2 Modules 3 (API) and 4 ([shared components, section 7](medical-request-04-shared-components.md#7-step-2-additions-step-2-module-4)) |

All paths are relative to `frontend/src/features/medical-requests/`.

## 1. What the user sees

Step 2 of 5 ("Service & Coverage"), with Step 1 shown as completed in the stepper and still clickable:

- **Select Medical Service(s)**: the client's service types as cards, any number of them (checkbox semantics). "Other Medical" asks for a description (required to move on, at most 200 characters).
- **Select Procedure / Package**: only the packages valid for the selected services and the purpose. It's required only when at least one exists; otherwise it reads "No package for these services. You can continue without one." When a change of services makes the chosen package invalid, it is cleared and a notice says so.
- **Coverage & Entitlement**: Company Covered, Partially Covered or Crew Self-Pay. "Based on company policy" shows while the choice equals the policy default, "Changed from policy default (…)" when it doesn't. Partially Covered asks for the company's share (1–99%) and shows "Company 70% · Crew 30%".
- **Package Inclusions**: what the chosen package includes, from the API, in three columns (two on tablets, one on phones), with "If required" on conditional lines.
- **Right rail**: the Request Summary gains Services, Package and Coverage rows ("—" until chosen); the second panel becomes **AI Insights – Package Recommendation**, with loading, empty, "none" and error states and **Apply recommendation**, which selects the package and its services (keeping other services already chosen).
- **Footer**: Cancel, Back (to Step 1, keeping everything), Save as Draft (Step 2 may be incomplete), and **Next: Clinic & Schedule**, which checks Step 2 as complete and saves before moving on.

## 2. How it works

| Concern | Where |
|---|---|
| Step 2 values in the shared form (`serviceTypeIds`, `otherServiceText`, `package` {id, name}, `coverageType`, `companySharePercent` as typed) | `create/wizard/formModel.ts` |
| Unsaved changes **per part** (`requestDetails`, `serviceCoverage`): each step saves only its own part | `formModel.ts` (`PART_OF`), `MedicalRequestFormProvider.tsx` |
| Package options for the current selection and purpose, the clearing notice, and the coverage default | `create/wizard/useServiceCoverageData.ts` |
| Prefill when Next moves from Step 1 to Step 2: the service with the purpose's code, the coverage from the policy; once per draft, only empty choices | `create/steps/ServiceCoverageStep/prefillServiceCoverage.ts`, run through the step config's `prepare` |
| Client rules in `draft` and `advance` mode, the same keys and messages as the API (11.4, 11.6) | `serviceCoverageSchema.ts` |
| Saving: `save(part, mode)`; on Step 2 any unsaved Step 1 changes are saved first; the step with the fields to fix is shown | `create/wizard/useDraftSaving.ts`, `MedicalRequestWizard.tsx` |
| The rail panel per step | `wizardConfig.ts` (`railPanel`), `CreateMedicalRequestPage.tsx` |
| A reopened draft with `serviceCoverageComplete` marks Step 2 as reached | `useDraftSaving` `onLoaded` → `useMedicalRequestWizard.reach` |
| API clients and mocks | `services/lookupService.ts` (service types, packages, package details, coverage default), `recommendationService.ts` (`package`), `draftService.ts` (`updateServiceCoverage`), `mockServices.ts` |

Server errors land on the fields with the same keys; a stale version offers a reload, exactly as on Step 1. Without `medical-requests.create`, Save as Draft is hidden and Next is disabled on both saving steps.

## 3. Changes to what Step 1 built (approved in section 11.9 unless noted)

1. The shared form holds Step 2's values; `setSaved` takes the part that was saved; unsaved changes are tracked per part.
2. `useDraftSaving.save()` is step-aware: `save(part, mode)`, returning which step needs fixing.
3. `wizardConfig.ts`: `savesDraft` became `draftPart`, plus `railPanel` and an optional `prepare`. The step state moved from the wizard card to the page, which shows the step's rail panel.
4. **Not in 11.9, for review:** Next now names the next step on every step ("Next: Service & Coverage" on Step 1), as the mockup does for Step 2. A changed value now also clears its error when the value and the error key differ (`crewMember` → `crewMemberId`, `package` → `packageId`); before, the crew member's error stayed until the next save.
5. AI Assist keeps its disabled "View Recommended Package" button; its note now says the package is shown on Step 2.

## 4. Verification

- `npm run lint`, the type check and `npm run build` pass.
- The real page on mock services in headless Edge (a temporary page, deleted afterwards), **38 checks**: Step 1 → Next prefills PEME and Company Covered with the policy hint; the Summary rows; Next without a package is refused; choosing the package shows its 8 inclusions with "If required", three columns; Partially Covered shows the policy-change note, needs a share, refuses 0 even as a draft, shows the split; Other needs its text; unchecking PEME clears the package with a notice; Apply recommendation restores it and shows "applied"; Back to Step 1 and the stepper back to Step 2 keep every value; Save as Draft saves; Next reaches the Step 3 placeholder with Step 2 completed; one column of inclusions on a phone; no console errors.
- **Against the local API** (Step 2 Module 6): the screen on the real API and developer database passed, apart from the policy note, which needs a coverage policy that database doesn't have. See [section 11.12](../architecture/medical-request-draft.md#1112-verification).

## 5. Open points

- A service type or package deactivated after a draft saved it doesn't appear among the cards or options; the API still reports it in the draft, and Next then refuses it.
- If a reopened draft's package no longer matches, it is cleared (with the notice) as soon as the package list loads, even while Step 1 is shown.
- The share is a text box limited to two digits; a numeric keyboard on phones would need `inputMode` on the shared `TextField`.
