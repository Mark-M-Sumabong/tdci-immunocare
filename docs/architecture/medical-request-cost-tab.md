# Medical Request: the Cost & Coverage tab

**Status:** Module 0 approved 2026-12-21 with the recommended answers to Q1–Q8 and E1–E4. Module 1 (domain, calculations, `medical-requests.view-cost` and the tab gating) built 2026-12-21. Module 2 (tables, policy columns, snapshot writes, backfill, demo seed) built 2026-12-22. Module 3 (`GET .../cost-coverage`, the ViewCost gate, audit, the no-amounts-elsewhere check) built 2026-12-22. Module 4 (frontend building blocks: `MoneyText`, `DonutChart`, the pending tile, the table footer) built 2026-12-22. Module 5 (the tab, estimates) built 2026-12-22: **Part A is complete; Part B waits for a decision.** See sections 6 to 9 for what Modules 2 to 5 decided. The contract summary is in section 17 of [medical-request-detail.md](medical-request-detail.md).

The tab shows a request's estimated cost, its company coverage and crew share, the coverage policy and its limit, a cost breakdown and distribution, the cost approval and settlement steps, and rule-based insights. Part A (Modules 1–5) covers estimates and coverage. Part B (Modules 6–8: actual cost and settlement) is designed here but built only when approved after Part A.

## 1. Audit of the repository (2026-12-21)

### 1.1 The task's prerequisites, and what stands in for each

| Prerequisite in the task | In the repository | What this feature uses |
|---|---|---|
| SLA & Performance tab merged | Merged (`ebe3d59`, `92d4bc3`) | Its patterns, below |
| (tab, status) layout config, `TabSectionsRenderer` | The approved stand-in from Process Tracking and SLA: one server-side section list per tab, rendered by the tab itself (`SlaTab.tsx` `LAYOUTS` and its `render()` switch) | The same: `CostTabSectionTypes.Default`, rendered by `CostCoverageTab.tsx` |
| `MetricTile` | `components/data/MetricList.tsx` (`MetricTile`, `MetricList`) | Reused, plus a pending state (Module 4) |
| Chart setup | **No chart library** (decision S11). `TrendLineChart` is hand-written SVG; the dashboard's `ReadinessDonut` is specific to the dashboard | A new generic hand-written SVG `DonutChart` (decision C12), no new dependency |
| Per-tab PDF button | `FOOTER_PDF_BUTTONS` in `detail/footerPdf.ts` (prints the tab) | One more entry (C11) |
| Aggregate update on finalize | `SlaOutcomes.WriteAsync` inside the Finalize, Reject and Cancel transactions, plus an idempotent start-up backfill | The same shape for the estimate writes (C2) and, in Part B, the cost outcomes (C10) |
| Step 2 coverage | `MedicalRequest.CoverageType` (CompanyCovered, PartiallyCovered, SelfPay), `CompanySharePercent` (1–99, partial only), `CoverageOverriddenFromPolicy`; `CoveragePolicy` per client, optionally per purpose | Reused. The "Changed from policy default" note is the existing flag (there is no free-text note) |
| Step 3 clinic and confirmed appointment | `ClinicId`, the appointment fields, `ConfirmSchedule`, and `Reschedule` with `MedicalRequestScheduleChange` rows (from and to clinic) | Reused; the clinic change after approval comes from `Reschedule` (C2) |
| Package inclusions | `MedicalPackage` (per client) with `MedicalPackageInclusion` (name, kind, conditional, order; **no code**). PEME (`PEME-SEAFARER-STD`) has **9** inclusions, not 8: 7 procedures and 2 deliverables (certificate, digital results) | Priced through the price list (C1) |
| Procedures list | `MedicalRequestProcedure`, copied from the inclusions at confirmation, without a link back to the inclusion | Not needed in Part A; Part B matches lines to estimate items, not procedures |
| Document types and stage uploads | `DocumentType` per client with `Sensitivity` (Standard, Clinical, Clearance); new types via `StandardDocumentTypes.All` plus an idempotent data migration | Part B adds "Invoice / Statement of Account" (Standard) |
| Closed-request guard | `MedicalRequest.IsClosed` (Completed, Rejected, Cancelled), `ClosedRequests` (409 `request-closed`) | Part B (C10) |
| AGENTS.md | Not in the repository | `docs/architecture/*`, as for the earlier features |
| Level 3 evaluator, module availability, ownership | `[RequirePermission]`, the store's decision-8 check and the client query filter | The same, as on every request-detail endpoint |
| ViewCost, ManageCost, ConfirmSettlement | Missing; no cost or finance permission exists | Added the catalog way (C6) |

### 1.2 What exists that this feature must not duplicate or break

- **The tab already exists, as a placeholder.** Its id is `cost-coverage`: in `RequestDetailTabs` on the server, in `REQUEST_TABS` and the tab labels on the client, and in the routes doc. It is visible to everyone who can open a request (detail decision 9) and shows "coming soon".
- **`CoveragePolicies` already exists.** It has the client, an optional purpose, the type, the share and an active flag. It has no name, version or limit. It is extended here, not replaced (C3).
- **No money anywhere.** There are no prices, amounts, currencies or limits in the schema, the API or the frontend, and no money formatter.
- **Coverage type and share are shown today without a permission:** on the Overview's Creation Details card, the Clinic Schedule card and the submission confirmation. They are Step 2 choices, not amounts (C6).

## 2. Decisions to approve

### C1: What gets priced (question 1)

**A price list per clinic, of priced items.** Each item is one of:
- **a package bundle,** priced once and covering a set of that package's inclusions;
- **a single inclusion,** priced on its own.

Extra items added at billing are Part B only (C10).

**`ClinicPriceListItems`** (per client):
- `ClinicId`, `ItemCode` (unique per clinic, e.g. `PEME-BASIC`), `ItemName`, and `Kind` (`Bundle` or `Inclusion`);
- `PackageId`, plus `InclusionId` for an inclusion item;
- `Price` `numeric(18,2)` and `Currency` (`PHP`);
- `EffectiveFrom` and `EffectiveTo` (dates on the client's calendar, `EffectiveTo` exclusive and nullable), and `Version` (1, 2, … per clinic and item code).

A bundle lists the inclusions it covers in **`ClinicPriceListItemInclusions`**, which references the inclusion ids (inclusions have no code). Versions of one item code never overlap: the writers check (`ClinicPriceLists.Conflicts`), and the database refuses a repeated version number and a second open version (`EffectiveTo` null). There is no exclusion constraint: it would need the `btree_gist` extension, which the project already declined for clinic slots (Module 2). A price change is a new version from a date, and old versions are never edited.

**Which version applies:** the version whose range contains the snapshot's date, on the client's calendar.

**How the 9 PEME inclusions map onto cost items** (seed, C3.1): four rows, as the mockup shows four:

| Cost item | Kind | Covers |
|---|---|---|
| PEME Examination (Basic) | Bundle | Medical History & Physical Exam, Laboratory Tests, Chest X-ray, ECG, Vision & Hearing Test, Fit-to-Work Evaluation |
| Drug & Alcohol Test | Inclusion | Drug & Alcohol Test (conditional) |
| Seafarer Medical Certificate | Inclusion | Seafarer Medical Certificate |
| Digital Results to ImmunoCare | Inclusion | Digital Results to ImmunoCare, priced ₱0.00 |

**The estimate's rows, in this order:**
1. Bundles first, in price-list order, when all their inclusions are in the request's package.
2. Then each inclusion not covered by a bundle that has its own price.
3. An inclusion with no price at that clinic is **not a row**. The estimate is marked `incomplete`, and an insight names how many components have no price (C9).

**Conditional inclusions** (the drug test) are **in the estimate.** A budget covers the case where the test is needed. The row says "If required".

### C2: The estimate snapshot (question 2)

The tab is not shown for drafts (404, as on Process Tracking and SLA), so the snapshot starts at Submit.

| When | What happens | In the transaction of |
|---|---|---|
| **Submit** | The first snapshot: the clinic's prices effective on the submission date, the coverage from Step 2, and the policy's limit | `SubmissionSession.CommitAsync` |
| **Approve** | **Re-priced once** with the prices effective on the approval date, then **frozen** (`FrozenAt`). The policy is read again too | `RequestDecisionSession.CommitAsync` |
| **Reschedule to another clinic** (after approval) | **A new snapshot**, reason `ClinicChanged`, with the new clinic's prices on the reschedule date. The coverage type, share and limit stay as approved. The frozen approved snapshot is kept | `RequestSchedulingStore` `CommitAsync` |
| Reject, Cancel | Nothing changes; the last snapshot stays | n/a |

- **Edit can't change the estimate.** Edit (Pending Approval only) can't change services, coverage, clinic or schedule (actions doc, E3), so the estimate needs no refresh between Submit and Approve except for price changes, and Approve covers those.
- **Why recalculate on a clinic change:** the estimate should be what the clinic doing the work charges, and settlement in Part B is matched against it. The approved figure isn't lost: the tab shows "Estimate changed after the clinic changed on {date}: from ₱X to ₱Y" (an insight), and both snapshots are in the history.
- **Snapshots are append-only.** Each has a sequence number, a reason (`Submitted`, `Approved`, `ClinicChanged`, `Backfilled`), who and when, and `IsCurrent` on the latest.
- **A price-list change after approval** never changes the estimate.
- **Never blocks an action.** A clinic without prices gives an empty, `incomplete` snapshot. Only a database failure rolls the action back, as with the SLA outcome writes.

### C3: The coverage policy (question 3)

**Extend `CoveragePolicies`** with:
- `Name` (e.g. "Company Medical (PEME)");
- `Version` (int, starting at 1);
- `LimitPerRequest` `numeric(18,2)` (nullable, meaning no limit);
- `Currency`.

Existing rows get a name built from the type ("Company Covered"), version 1 and no limit, so **nothing changes for them.** The resolution rule (the purpose's active policy, else the client default) is unchanged. A new version is a new row, and the old one is deactivated; requests keep the version they were estimated with, because the snapshot stores the policy id, name, version and limit.

- **Per-crew yearly limit: not now.** It needs every request's covered amount for a crew member and year, with locking across requests, and is only meaningful once actual costs exist (Part B). The column can be added later without changing the per-request rule. `TODO(cost-yearly-limit)`.
- **Remaining Limit** = the policy's limit per request minus the company-covered amount of this request, never below ₱0.00. With no limit, the tile shows "No limit".
- **The request's coverage type and share stay the source of truth** (Step 2, possibly changed from the policy). The policy supplies the name, version and limit only.

#### C3.1 Seed data (development seed, **for business review**)

**Demo client, purpose PEME:** a policy "Company Medical (PEME)", version 1, `CompanyCovered`, limit ₱10,000.00 per request. It has the same type as today's client default, so the Step 2 default *value* is unchanged; its "based on" source becomes the PEME policy (change E2).

**PEME price lists:**

| Clinic | PEME Examination (Basic) | Drug & Alcohol Test | Seafarer Medical Certificate | Digital Results | Total |
|---|---|---|---|---|---|
| HealthFirst Medical Center | ₱6,500.00 | ₱800.00 | ₱500.00 | ₱0.00 | ₱7,800.00 |
| MetroHealth Diagnostic Center | ₱7,200.00 | ₱900.00 | ₱500.00 | ₱0.00 | ₱8,600.00 |
| WellCare Family Medical Clinic | none: **it doesn't offer PEME** in the seed | | | | |

All prices are effective from 2026-01-01 as version 1.

**Benchmark (C5):** PEME ₱7,500.00 – ₱9,000.00.

### C4: How costs are split (question 4)

One pure function, `CostSplitCalculator`, on the server only.

1. **Per row:** `companyWanted = round(price × share / 100)`, where the share is 100 for CompanyCovered, the request's `CompanySharePercent` for PartiallyCovered, and 0 for SelfPay.
2. **The limit is used up row by row, in table order:** `company = min(companyWanted, limitLeft)`, then `limitLeft -= company`. With no limit, `company = companyWanted`.
3. `crew = price − company` for each row.
4. **Totals are the sums of the rows**, so the table always adds up exactly.
5. **Percentages shown** are `company total / cost total × 100`, rounded to one decimal place (0.0% when the cost is 0).

- **Rounding:** to the centavo, **half away from zero** (`MidpointRounding.AwayFromZero`; ₱0.005 → ₱0.01). This is what people expect when checking by hand. Banker's rounding (half-even) would surprise them on a statement. Rounding happens only in step 1, once per row. Everything else is exact addition and subtraction of `decimal`.
- **Coverage Status:**

| Status | When |
|---|---|
| **Not Covered** | SelfPay |
| **Exceeds Limit** | The limit reduced the company amount: total company < total wanted |
| **Covered** | CompanyCovered and within the limit |
| **Partially Covered** | PartiallyCovered and within the limit |

### C5: Benchmark (question 5)

**Recommended: a configured range per client and purpose now** (`ClientCostBenchmarks`: client, purpose, min, max, currency), seeded PEME ₱7,500–₱9,000 for review.

The company's own average needs **actual** costs from completed requests, which only Part B records. Part B then adds the data-driven benchmark from the cost outcome rows, with a minimum sample (the SLA tab's `MinSample` pattern), and falls back to the configured range below it (C10).

### C6: Permissions (question 6)

| Permission | Code | Part | Grants |
|---|---|---|---|
| **ViewCost** | `medical-requests.view-cost` | A | The tab and every amount, limit and settlement detail |
| **ManageCost** | `medical-requests.manage-cost` | B | Record and correct actual costs |
| **ConfirmSettlement** | `medical-requests.confirm-settlement` | B | Update settlement status |

- **Added the catalog way,** as `ViewSlaAnalytics` was: constants plus `Permissions.All` entries, granted to **no** role. Administrator gets them through `Permissions.All` and the role sync. Part B's two are added only in Part B.
- **Without ViewCost, `cost-coverage` is not in `visibleTabs`** (change E1 to detail decision 9), and `GET .../cost-coverage` answers 404.
- **Cost fields elsewhere:** no response contains an amount, a limit or a settlement detail today, and **none will**. The cost endpoint is the only place. A regression test checks the Overview, Request Details and print-summary responses for a viewer without ViewCost.
- **Coverage type and company share % stay visible** on the Overview and Clinic Schedule cards, as today. They are Step 2 choices made by the requester, not amounts, and hiding them would change existing tabs.

### C7: How amounts travel in the API (question 7)

**Decimal strings with two decimals, plus a currency code:** `{ "amount": "8200.00", "currency": "PHP" }`.

- They are exact and read as written, they match `numeric(18,2)`, and they can't be added up by accident in the browser.
- Integer centavos would also be exact, but they are easy to misread ("820000") and invite arithmetic.
- **Percentages** are strings with one decimal: `"87.5"`.
- **The frontend only formats:** `MoneyText` parses the string's digits for `Intl.NumberFormat('en-PH', { style: 'currency', currency })`, with no arithmetic.

### C8: The tab layout and statuses

- **One layout, `default`, for every status except Draft** (404). For Rejected and Cancelled, the tab shows the last snapshot.
- **The address keeps the existing tab id: `/medical-requests/{id}/cost-coverage`**, and the API is `GET /api/medical-requests/{id}/cost-coverage` (question Q1). The footer button reads **Download Cost Report (PDF)**.

| Area | Sections |
|---|---|
| Main column | `costOverview`, `coverageDetails`, `costBreakdown`, `costDistribution` |
| Side column | `costSettlementTracker`, `costInsights` |

- **Basis:** the response says `basis: "estimated"` until actual costs exist (Part B), then `"actual"`. Labels switch on this value only.
- **Actual-cost fields in Part A** are `null`. The frontend shows "—" with "Available after clinic billing".
- **No snapshot** (a request that was never priced, such as an old request at an unpriced clinic) gives each section an empty state.
- **Each section is built separately.** One failing section is sent as `{ type, error: true }` and doesn't break the others, as on the SLA tab.

### C9: Insights (estimate rules, Part A)

Every rule has a key under `medicalRequests.detail.cost.insights.*`. Its parameters are amounts as strings, percentages, dates and clinic names only.

| Key | When | Tone |
|---|---|---|
| `covered-full` | Covered | success |
| `covered-partial` | Partially Covered: "Company pays {percent}%; crew share {amount}" | info |
| `self-pay` | Not Covered | warning |
| `exceeds-limit` | Exceeds Limit: "Over the {limit} limit by {amount}" | danger |
| `no-crew-share` | Crew share ₱0.00 | success |
| `within-benchmark` / `above-benchmark` / `below-benchmark` | Compared with the benchmark range | success / warning / info |
| `components-unpriced` | The estimate is incomplete: "{count} components have no price at {clinic}" | warning |
| `estimate-changed` | The current snapshot's reason is `ClinicChanged`: "Estimate changed from {from} to {to} after the clinic changed on {date}" | info |

Part B adds the rules that need actual costs: `within-estimate` ("₱300.00, 3.5% saved") and `over-estimate`.

### C10: Part B preview (design only, question 8)

- **Recording:** an internal user enters actual costs from the clinic's invoice or statement of account, from **ForReview** (Results & Clearance) onward, or at finalizing.
  - Lines are matched to the current estimate's items. **Extra items** need a reason.
  - An invoice document reference is required: a new document type, "Invoice / Statement of Account", with Standard sensitivity.
  - Coverage and crew share are recalculated with C4 and the snapshot's policy and limit.
- **Settlement:** `Pending` → `Invoiced` → `Paid`, or `Disputed` / `Waived` from Pending or Invoiced. It records the invoice number, invoice date, paid date and payment reference only. **No bank, card or payroll details.**
- **Corrections:** a reason is required, and a history row keeps the before and after amounts.
- **Closed requests** accept only settlement updates after Finalize. Recording and corrections are refused with `request-closed`.
- **Cost outcome rows** (actual total, company, crew, by purpose and clinic) are written in the Finalize transaction, the SLA way. They are the data-driven benchmark (C5).
- **Endpoints,** each with the request `version` (concurrency) and an `Idempotency-Key`:
  - `PUT /api/medical-requests/{id}/actual-costs` (ManageCost)
  - `POST /api/medical-requests/{id}/cost-corrections` (ManageCost)
  - `PUT /api/medical-requests/{id}/settlement` (ConfirmSettlement)

### C11: The Cost Report PDF (question 9)

Decision 6, D7 and S10 stand: **no server PDF.** Download Cost Report (PDF) prints the tab, `TODO(pdf)`.

- **Permission:** the tab exists only with ViewCost, so the printout respects it by construction.
- **Audit:** the server records the tab view, one entry per page load (decision 7). The print itself happens in the browser, so the server doesn't see it, exactly as for the SLA and Process reports.

### C12: Frontend building blocks (Module 4)

| Component | What |
|---|---|
| `components/data/MoneyText` | Formats `{amount, currency}`; no arithmetic |
| `components/data/DonutChart` | Hand-written SVG. The total is in the centre, and a legend shows each amount and %, with the percentages taken from the server. It has a text alternative (a visually hidden table), colours from CSS variables for the light and dark themes, and keyboard focus on legend items |
| `MetricTile` | Gets a `pending` state: "—" and a hint line |
| `DataTable` (the spec's `DataTableCard`) | Gets an optional footer (total) row. Its number columns already align with `align: 'end'` |
| The settlement tracker | `HorizontalWorkflowTracker` (`numbered`); there is no compact variant |
| Statuses | `StatusBadge` already takes any label and tone; the cost statuses get their labels and tones in the feature's config, as Process Tracking and SLA do |

## 3. Changes to existing behaviour (need approval)

1. **E1:** The Cost & Coverage tab is shown only to viewers with ViewCost, so today's "coming soon" placeholder disappears for everyone else. Only Administrator holds ViewCost until a role is granted it.
2. **E2:** The demo client gets a PEME coverage policy. Step 2's default for PEME is still Company Covered, but its "based on" text names the PEME policy instead of the company default.
3. **E3:** Submit, Approve and Reschedule each also write the estimate in their own transaction. Their responses don't change. A database failure writing the estimate rolls the action back, as the SLA outcome writes do.
4. **E4:** `CoveragePolicies` gets four new columns, with values for the existing rows that change nothing.

No other tab changes, for any status.

## 4. Open questions, with recommendations

| # | Question | Recommendation | Why |
|---|---|---|---|
| Q1 | The address: the spec's `/cost`, or the existing `cost-coverage` id? | **Keep `cost-coverage`** (page `/medical-requests/{id}/cost-coverage`, API `.../cost-coverage`) | The id is already in the server's tab list, the client's tab list, the labels and the routes doc. Renaming changes an existing published address for no gain |
| Q2 | Conditional items (the drug test) in the estimate? | **Yes, marked "If required"** | A budget should cover the case where the test is needed; Part B's actual cost then shows the saving |
| Q3 | Per-crew yearly limit? | **Not now** (`TODO(cost-yearly-limit)`) | It needs actual costs and cross-request locking; the per-request limit covers the spec's example |
| Q4 | Rounding? | **Half away from zero, once per row** | It matches hand checks, and the table always adds up |
| Q5 | Benchmark? | **A configured range now; data-driven in Part B** | There are no actual costs to average until Part B |
| Q6 | Amounts in the API? | **Decimal strings** (`"8200.00"`) with a currency | Exact, readable, and not added up by accident |
| Q7 | WellCare prices? | **None:** it doesn't offer PEME in the seed | Pricing a service a clinic doesn't offer would be misleading demo data |
| Q8 | Backfill for existing requests? | **Yes:** prices effective on the approval date, or the submission date when not approved, with reason `Backfilled`. Requests at an unpriced clinic get an empty `incomplete` snapshot | The tab works for every existing request, and the flag shows which figures were reconstructed |

## 5. Modules

| Module | What |
|---|---|
| 0 | This design and the contract (section 17 of the detail doc) |
| 1 | Domain and Application: price list, policy extension, snapshot, `CostSplitCalculator`, insights, benchmark, section builders, ViewCost in the viewer context |
| 2 | Infrastructure: the four new tables, the policy columns, the benchmark table, the seed, the snapshot writes in Submit, Approve and Reschedule, the backfill; migration plus idempotent reviewed script |
| 3 | API: `GET .../cost-coverage`, the ViewCost gate, audit, and regression tests that no other response carries cost fields |
| 4 | Frontend building blocks (C12) |
| 5 | The tab (estimates). **Then stop for the Part B decision** |
| 6–8 | Part B, only when approved |

## 6. Module 2: what was built (2026-12-22)

**Migration `CostCoverage`** (additive only; the idempotent script was generated and reviewed):
- `CoveragePolicies` gets `Name`, `Version` (default 1), `LimitPerRequest` `numeric(18,2)` (null: no limit) and `Currency` `char(3)` (default `PHP`). Existing rows are named after their type ("Company Covered") before the name check is added, so nothing changes for them (E4).
- New tables: `ClinicPriceListItems`, `ClinicPriceListItemInclusions`, `MedicalRequestCostEstimates`, `MedicalRequestCostEstimateItems`, `ClientCostBenchmarks`. Every reference includes `ClientId`.
- **Constraints:** money is never negative; an estimate's total is company + crew, and so is every row; at most one current estimate per request and one sequence number once; currency is three capital letters; a price-list version number is used once, and only one version per item code is open; an inclusion item has an inclusion and a bundle doesn't; benchmark min ≤ max.

**Snapshot writes (C2, E3)**, in the action's own transaction, after its save:

| Action | Writer | Pricing date |
|---|---|---|
| Submit | `CostEstimates.WriteOnSubmitAsync` in `SubmissionSession.CommitAsync` | The submission time, on the client's calendar |
| Approve | `CostEstimates.WriteOnApproveAsync` in `RequestDecisionSession.CommitAsync` (Reject writes nothing) | The approval time |
| Reschedule | `CostEstimates.WriteOnRescheduleAsync` in `RequestSchedulingSession.RescheduleAsync` (Confirm writes nothing) | The reschedule time; only when the clinic changed |

A database failure rolls the action back (a test forces one on Approve). A clinic without prices, or a price list in more than one currency, gives an unpriced, incomplete estimate instead of blocking the action.

**Backfill (Q8):** the start-up task `Cost estimate backfill` runs after the SLA backfill. It gives every non-draft request **with a package** and no estimate a `Backfilled` snapshot. It prices on the approval date and freezes it there, or on the submission date when the request wasn't approved. `TakenAt` is that moment; the row's `CreatedAt` says when the backfill wrote it. Running it again adds nothing.
- **Requests without a package are skipped:** there is nothing to price. The bulk demo requests have none, so they show the tab's empty state (C8). The result counts them.

**Demo seed (C3.1, C5), for business review:** `DemoCostSeeder` adds the PEME policy (Company Covered, limit ₱10,000.00), the HealthFirst and MetroHealth PEME price lists (four items each, from 2026-01-01, version 1) and the PEME benchmark (₱7,500.00–₱9,000.00). WellCare gets no prices (Q7).
- A **new** database gets them from `--seed-demo-data`.
- **A developer database seeded earlier** gets them from a new Development-only command, `dotnet run --project backend/src/ImmunoCare.Api -- --seed-demo-costs`. It applies the pending migrations, adds what is missing, removes the demo client's **empty backfilled** estimates (left by an API start before the seed) so they can be priced, and runs the backfill. It never touches an estimate an action took, and running it again changes nothing.

**Other decisions in Module 2:**
- `ClinicPriceListItemInclusions` and `MedicalRequestCostEstimateItems` have audit fields, as every business table must (`DatabaseStandardsTests`).
- E2 is now visible: Step 2's coverage default for PEME comes from the PEME policy (source `purpose`); every other purpose still uses the client default. `ServiceCoverageTests` was updated to say so.

## 7. Module 3: what was built (2026-12-22)

**`GET /api/medical-requests/{id}/cost-coverage`** (contract: section 17.3 of [medical-request-detail.md](medical-request-detail.md)):
- `RequestDetailController.CostCoverage` calls `IRequestDetails.GetCostCoverageAsync`, which builds the tab with `CostTabBuilder` from the stored snapshots and the purpose's benchmark (`ICostCoverageStore`, read-only, untracked, scoped by the client filter). Nothing is priced on read: every amount is the snapshot's.
- The benchmark is read in the current snapshot's currency; a range in another currency is ignored.

**The ViewCost gate (C6):**
- Checked in the service, first, so a viewer without it causes no read of the request or its costs. The answer is 404, as for a tab that doesn't exist.
- The controller writes the refusal to the access log as `access.denied` with the route and the missing permission and no request id, the same detail the 403 logging writes. So the log still shows the attempt, while the 404 matches the contract.
- `[RequirePermission(ViewCost)]` was not used: it answers 403.

**Audit:**
- `medical-request.viewed`, detail `request {id}: cost-coverage`, unless the user viewed the request in the last 30 minutes (decision 7), as on the SLA tab.
- **Q-M3-1 (approved 2026-12-22):** every answer is also logged as `medical-request.cost-viewed`, detail `request {id}: cost`, whatever the window, as clinical results are. So the log always shows who saw amounts. The Audit page labels it "Viewed request costs".
- If either entry can't be written, nothing is served.

**No amounts elsewhere:** a database test prices a request (Partially Covered, 75%), approves it, and serializes the frame, Overview, Request Details (the printed summary), Documents, Process Tracking and SLA responses, for a viewer with and without ViewCost. None contains an amount, the limit, the policy name or a money field.

**Tests:**
- Unit (`RequestDetailServiceTests`): refusal before any read, 404 cases, built from the snapshot with the benchmark, empty state.
- Endpoint (`CostCoverageEndpointTests`, 8): every section, amounts as strings, the empty state, `visibleTabs`, 404 and the logged refusal without ViewCost, 403 without `medical-requests.view`, cross-client, draft and unknown, logging once and fail-closed.
- Database (`CostCoverageTests`, 2 more): the tab from a real snapshot with no amount in any other response, and the reads scoped to the client.

## 8. Module 4: what was built (2026-12-22)

The building blocks of C12. Nothing on screen changes yet: the tab that uses them is Module 5.

| Piece | What |
|---|---|
| `utils/money.ts` | `formatMoney({ amount, currency })` → "₱8,200.00"; `formatPercentText("83.3")` → "83.3%"; `percentTenths("83.3")` → 833, for drawing only |
| `components/data/MoneyText` | An amount, or "—" (hidden from screen readers) for none; tabular figures |
| `components/data/DonutChart` | The part-to-whole ring, its legend and a visually hidden table |
| `components/data/donutGeometry.ts` | The ring's arcs from the server's shares |
| `MetricTile` | `pending`: a greyed "—" and the caller's hint ("Available after clinic billing") |
| `DataTable` | `footer`: a totals row by column id; on narrow screens, one more card |

**No floating point for money (17.1).** `formatMoney` never turns an amount into a number. It checks the text (`-?digits.two digits`), groups the digits as text and asks `Intl.NumberFormat('en-PH')` only for the currency's symbol and where it goes, using a sample value. So "9999999999999999.99" keeps every digit. Text the API should never send (a malformed amount, an unknown currency) is shown as it came, with its code. The donut reads the server's shares as whole tenths of a percent, and only to size its arcs: nothing is added up or shown from them. The arcs are sized by the sum of the shares, so 99.9% or 100.1% after the server's rounding still closes the ring.

**The donut (C12):**
- It starts at twelve o'clock and runs clockwise, in the server's row order. Each part's colour comes from its place: four fixed slots, then a neutral grey (never cycled). A 0% part is listed but not drawn; a single part is the whole ring.
- Pointing at a part, or focusing its legend entry, shows that part's amount and share in the centre and fades the others; otherwise the centre shows the total. Legend entries take keyboard focus.
- A 2px surface-coloured edge separates neighbouring parts. A visually hidden table (item, amount, share, total) is the text alternative.
- The donut was kept as approved (C12), although the charting guidance prefers a segmented bar for part-to-whole. It suits a glance at no more than four parts whose amounts are listed beside it, and doesn't ask anyone to compare close values.

**Colours (new CSS variables `--series-1` to `--series-4`, `--series-other`, in `index.css`):**

| Slot | Colour |
|---|---|
| 1 | `--blue-600` `#1d4ed8` |
| 2 | orange `#f47230` |
| 3 | `--teal-500` `#14b8a6` |
| 4 | brown `#9a3412` |
| after 4 | grey `#94a3b8` |

- They were checked with a palette validator on the white surface for 2, 3 and 4 parts, **including the pair where the ring closes** (the last part next to the first). Every check passes: worst colour-blind separation ΔE 14.9, worst normal-vision ΔE 28.1 (targets 8 and 15).
- Orange and teal are below 3:1 against white, so every part is named in the legend and the table, never by colour alone.
- Purple, magenta and amber were rejected: purple is too close to blue for colour-blind readers, magenta too close to orange, and amber is the warning status colour.
- The app has no dark theme, so only light was chosen.
- More than four parts would need folding into "Other" on the server (the browser never adds amounts). The seed has four.

**Tests:** `money.test.ts` (formatting, every digit kept, signs, what it refuses) and `donutGeometry.test.ts` (start and direction, the ring closing at 99.9% and 100.1%, the large-arc flag, 0% and single parts, fixed slots). Vitest has no DOM yet (hardening Q3), so the components were checked by rendering them to HTML and looking at wide and narrow screenshots.

**Also in this module:** Q-M3-1 (section 7), approved on 2026-12-22: the `medical-request.cost-viewed` entry and its label "Viewed request costs" on the Audit page.

## 9. Module 5: the tab (2026-12-22)

**`/medical-requests/{id}/cost-coverage`** now shows the tab, for viewers with ViewCost (only Administrator until a role is granted it, E1). Files are in `features/medical-requests/detail/tabs/cost/`: the types, `services/costService.ts`, `useCostCoverage.ts`, `costText.ts`, `CostTab.tsx` and one component per section. The texts are in `i18n/cost.en.ts` (`medicalRequests.detail.cost.*`).

| Column | Section | What it shows |
|---|---|---|
| Main | Cost Overview | Estimated cost; Actual cost pending ("Available after clinic billing"); company and crew amounts with their shares |
| Main | Coverage Details | Coverage type and share, the Coverage Status badge, the policy with its version, the limit and what remains; a note when Step 2 changed the policy's default |
| Main | Cost Breakdown | One row per item: provider, estimated, actual ("—"), company, crew, an "If required" badge; the server's totals as the footer row; a warning when the estimate is incomplete |
| Main | Cost Distribution | The donut, with "Other items" for the server's folded slice |
| Side | Cost & Settlement | The numbered tracker: Cost Estimated and Coverage Confirmed with their times; Final Cost and Settlement upcoming (Part B), or stopped for Rejected and Cancelled |
| Side | Cost Insights | The server's insights with amounts, percentages and dates formatted; an unknown key shows nothing |

- **Statuses:** Covered (success), Partially Covered (info), Exceeds Limit (danger), Not Covered (warning). An unknown status is shown as sent, neutral.
- **No estimate:** a single panel explains that requests are priced from their package and clinic at submission, instead of six empty sections. One failed section says so; the others still show.
- **Loading:** only while the tab is open, and again after an action on the page (Approve, Reschedule and the others call `refresh`). **It doesn't reload when the window regains focus,** unlike Process Tracking and SLA: costs change only through actions, and every load is a `cost-viewed` audit entry (Q-M3-1).
- **Footer:** Download Cost Report (PDF) prints the tab (`TODO(pdf)`, C11). The tab exists only with ViewCost, so the printout respects it.
- **The other tabs are unchanged.** The page's only change is the new branch for this tab, before the placeholder that Notes and Audit Trail still use.

**Q-M4-1 (approved 2026-12-22):** with more than four priced rows, the server sends the first three slices and one more, flagged `"other": true` with an empty name, holding the rest added up in decimal. Its share is worked out like any other. The browser names it "Other items". Four or fewer priced rows are sent as they are.

**Tests:** `costText.test.ts` (insight texts for every key, amounts in the tab's currency, singular and plural, unknown keys, status badges, the empty state). On the server, a unit test for the "Other" slice. The tab was checked from a static render at desktop and phone widths; the browser check against the real API is Module 6 (IM-219).

