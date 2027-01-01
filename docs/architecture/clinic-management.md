# Clinic Management: the clinics, their calendars, prices and contracts

**Status:** approved 2027-01-01, with every recommendation (Q1 to Q10) and the changes L-1 to L-4, and built: sections [12](#12-module-a1-as-built) to [17](#17-module-d-verification).

## 1. Goal

Medical requests already depend on clinics: which services they offer, when they are open, how many crew fit in a slot and what they charge. **Today only a developer can change any of that.** This module lets the company maintain it, and shows what a change does to booked appointments before it is saved.

It answers:

1. Which clinics do we work with, and what do they offer?
2. When are they open, and how full are they?
3. What do they charge, and from when?
4. Is anything about to lapse: an accreditation, a contract, a price?
5. If a clinic closes on a day, whose appointments does that affect?

**Out of scope:** a clinic portal or logins for clinics; sending anything to a clinic (`TODO(clinic-integration)`); ratings, reviews and completion rates; maps and photos; invoices and payments; editing medical packages, service types or coverage policies.

## 2. What exists already

| Need | What the repository has | Use |
|---|---|---|
| Clinic | `Clinic`: name, city, address, phone, email, time zone, slot length, capacity, accredited, active | Reuse, add a version |
| Accreditations | `ClinicAccreditation`: code and name. **No expiry date** | Add dates |
| Services, hours, closures | `ClinicServiceType`, `ClinicOperatingHours`, `ClinicClosure` | Reuse |
| Contacts | `ClinicContact`, made inactive and never deleted | Reuse |
| Prices | `ClinicPriceListItem`: versions by date, PHP, bundles and single inclusions; `ClinicPriceLists.Conflicts` | Reuse |
| Contracts | Only the words "clinics and contracts" in the permission names | New |
| Slots and availability | `ClinicSlots`, `ClinicAvailabilityCalculator` | Reuse. No second rule |
| Permissions | `clinics.view` (Administrator, Medical Officer, Crewing Officer), `clinics.manage` (Administrator) | Reuse |
| Menu | Hidden since 2026-12-31, with the dashboard shortcut "Clinic Directory & Contracts" | Show again |
| Screen parts | `KpiTile`, `SelectableTable`, `DetailPanel`, `MonthCalendar`, `StatusBadge`, `Dialog`, `CsvWriter` | Reuse |

**What the code check found**

1. **A clinic has no version.** Two people editing it would silently overwrite each other.
2. **Changing the hours, slot length or closures doesn't touch booked appointments.** A request keeps its date and time. If that time is no longer one of the clinic's slots, confirming it is refused, and somebody has to reschedule. Nobody is told today.
3. **An appointment keeps the time zone it was booked in**, but slots are counted by the clinic's local time. A new time zone would mix the two.
4. **Lowering the capacity** can leave a slot overbooked. Existing appointments stay, and the slot takes no more.
5. **An inactive or not accredited clinic, or one that no longer offers a service,** isn't offered for new requests, and the approval checks fail it. A request that already has it keeps it, and can still be confirmed or moved to another day there.
6. **Crew records and request pages show the clinic's current name.** A rename also shows on old ones. Estimates and generated documents keep the old name.
7. **Prices are frozen per request at approval**, so a new price never changes an approved estimate.
8. **`--seed-demo-clinics` puts the demo clinics back as they were**, including changes made here. It only runs in Development.

## 3. Rules

### 3.1 Clinic status

| Shown as | When | Offered for new requests |
|---|---|---|
| **Active** | Active and accredited | Yes |
| **Not accredited** | Active, but the company hasn't accredited it | No |
| **Inactive** | Switched off | No |

- This is today's rule, unchanged. Two switches decide it, not dates.
- **A clinic is never deleted.** Requests, records and estimates refer to it.
- Making it inactive or not accredited needs a reason, kept with the change.
- **A rename is for corrections.** A clinic that became another business is a new clinic.

### 3.2 Attention

Worked out when read. **Attention never blocks anything.**

| Code | When |
|---|---|
| `accreditation-expired`, `accreditation-expiring` | An accreditation's last valid day has passed, or is within 60 days |
| `contract-expired`, `contract-expiring`, `no-contract` | The same for the contract, or none was ever in force. A renewal that follows without a gap silences the warning |
| `no-prices` | The clinic can deliver a package that has no current price at all |
| `no-hours`, `no-services` | It can't be booked at all |
| `appointments-affected` | Upcoming appointments no longer fit its calendar |

`no-prices` shows only to viewers with `medical-requests.view-cost`. An inactive clinic shows only `appointments-affected`; one that isn't accredited yet shows everything, because it is being prepared.

### 3.3 Changes that affect appointments

An **affected appointment** belongs to a request in Pending Approval, Approved or Scheduled, lies in the future, and no longer fits: the day is closed, the time isn't a slot, or the clinic no longer offers one of its services. For a removed service this only informs: today's rules still let the appointment go ahead.

- **Before saving,** the page says how many appointments the change affects and lists the ones the user may open. The rest are only counted.
- **Saving needs a tick** ("I understand that this affects 3 appointments"). The server counts again; if the number has changed, it answers 409 with the new one.
- **Nothing is moved or cancelled by itself.** The requests stay as they are, and people reschedule them with today's flow where needed.
- **The requesters get a notice** in the app: the request's number, and that its appointment no longer fits.
- A booking made at the same moment as the change can still slip through. It then shows under `appointments-affected`, which is always worked out live.

| Change | Rule |
|---|---|
| Hours, closures, services | Allowed, with the check above |
| Slot length | The same. Every appointment that isn't on a new slot counts as affected |
| Capacity | Allowed. The page says how many slots become overbooked |
| Time zone | **Refused while there are upcoming appointments** (section 2, point 3) |
| Inactive or not accredited | Allowed. The page says how many open requests keep the clinic |

### 3.4 Prices

- **A price is never edited.** "Change price" adds a version from a date, today or later, and ends the one before.
- **A version that hasn't started can be withdrawn.** The one before then runs on. Only one change can wait at a time.
- **"Stop offering" ends an item** from a date without a new version. The end stays when the price changes before it.
- One currency, PHP. Amounts are decimal with two places, and never negative.
- A new item is a package bundle, with the inclusions it covers, or a single inclusion. Two bundles, or two single prices, of a clinic can't cover the same inclusion of a package at the same time, because an estimate uses only the first and silently ignores the other.
- Prices are **left out of the answers** without `medical-requests.view-cost`, including the number of prices and `no-prices`.

### 3.5 Contracts

- A contract has a reference, a first and a last day, notes (500) and an optional ended-early date with a reason.
- **A renewal is a new contract.** Contracts of one clinic can't overlap. One ended before it began is called off and never counts.
- **An expired contract warns and doesn't block** (Q3).
- **No file is attached yet** (Q4).

## 4. Privacy

- **No health data.** The appointments list shows a crew member's name only when the viewer may open that request. Everybody else sees numbers.
- **Contacts are personal data of clinic staff.** Only business contact details are kept, and `clinics.view` is needed to see them.
- Changes to clinics, contacts, prices and contracts go to the change history. Opening a clinic, its appointments when they name somebody, and exporting are in the access log.
- Another company's clinic answers 404.

## 5. The pages

### 5.1 `/clinics`: the directory

- **Tiles:** Active Clinics, Booked in the next 30 days (appointments and share of capacity), Needs Attention, Contracts expiring within 60 days. Each opens the rows it counts.
- **List:** clinic, city, services, accreditations, next open day, booked share, status, attention. Search, filters (city, service, accreditation, status, attention), sorting and pages.
- **Side panel:** contact details, today's hours, the next closures, attention, and Open Clinic.
- **Add Clinic** and **Export** (CSV).

### 5.2 `/clinics/{id}`: one clinic

| Tab | Shows | With `clinics.manage` |
|---|---|---|
| **Overview** | Details, status, accreditations, services, contacts | Edit each card |
| **Schedule** | Weekly hours, a month calendar with closures and how full each day is, slot length and capacity | Edit hours, add or remove closures |
| **Appointments** | The upcoming ones the viewer may open, and a count of the rest; affected ones first | |
| **Prices** | Current and future prices, and earlier versions. Only with `view-cost` | Add, change, stop, withdraw |
| **Contracts** | The current one and earlier ones | Add, end early |

Add Clinic asks for the name, city, time zone, services and hours. A new clinic starts as **not accredited**, so nobody books it before it is ready.

A clinic without data says so. No rating, photo or made-up figure is shown.

## 6. API

Base address `/api/clinics`. All need `clinics.view`; changes also need `clinics.manage`, a `version`, and an `Idempotency-Key` when they create something.

| Endpoint | Notes |
|---|---|
| `GET /`, `GET /summary`, `GET /filters`, `GET /export.csv` | List, tiles, the filters' choices, CSV |
| `GET /{id}` | The clinic, with the parts the viewer may see |
| `POST /`, `PATCH /{id}` | Name, city, address, phone, email, time zone |
| `PUT /{id}/status` | `{ active, accredited, reason }` |
| `PUT /{id}/accreditations`, `PUT /{id}/services` | The whole list |
| `PUT /{id}/schedule` | Hours, slot length, capacity |
| `POST /{id}/closures`, `DELETE /{id}/closures/{closureId}` | One day, or a range up to 60 days |
| `POST /{id}/impact` | What a change would affect. Saves nothing |
| `GET /{id}/calendar?month=`, `GET /{id}/appointments?affected=` | This month when left out; only those that don't fit |
| `POST /{id}/contacts`, `PATCH /{id}/contacts/{contactId}` | Made inactive, never deleted |
| `GET /{id}/prices` | Also `medical-requests.view-cost`, like every price change |
| `POST /{id}/prices`, `POST /{id}/prices/{itemId}/versions`, `…/end`, `…/withdraw` | |
| `GET`, `POST /{id}/contracts`, `POST /{id}/contracts/{contractId}/end` | |

**409 codes:** `stale-version`, `name-taken`, `appointments-affected` (with the number), `has-appointments` (time zone), `price-overlap`, `price-started`, `contract-overlap`, `contract-over` (it has ended or is in its last day) and `idempotency-key-reused`.

The lookups of Create Medical Request stay as they are, with their own permissions.

## 7. Data

Migration `ClinicManagement`; it only adds.

| Table | Change |
|---|---|
| `Clinics` | Nothing stored: the version is PostgreSQL's own row version, as for medical requests |
| `ClinicAccreditations` | `Number`, `ExpiresOn`, both optional |
| `ClinicStatusChanges` | New: from, to, reason, by, at |
| `ClinicContracts` | New |
| `ClinicChangeKeys` | New, in its own migration (Module B1): the `Idempotency-Key` of each command that added something |

**Speed:** the list and tiles with 200 clinics and 20,000 requests answer in under 500 ms on the test database.

## 8. Changes to existing behaviour (each needs approval)

| # | Change | Why |
|---|---|---|
| L-1 | "Clinic Management" returns to the menu, and "Clinic Directory & Contracts" to the dashboard's Quick Access, for users with `clinics.view` | They were hidden until built |
| L-2 | A new notice, "An appointment no longer fits the clinic's calendar", to the request's creator. It opens the request | Otherwise nobody learns of it |
| L-3 | The demo clinic seed leaves an existing clinic alone once somebody has edited it here | It would undo real edits in Development |
| L-4 | 2 grants: `clinics.view` and `clinics.manage` to the Clinic Coordinator (internal) | Q1 |

Booking, approving, rescheduling, estimates and crew records don't change.

## 9. Decisions

Approved 2027-01-01, as recommended.

| # | Question | Recommendation and reason |
|---|---|---|
| Q1 | Who maintains clinics? | **The Clinic Coordinator (internal), besides the Administrator.** They already deal with the clinics. Medical and Crewing Officers keep reading |
| Q2 | Who maintains prices? | **The Administrator only, for now.** It needs `clinics.manage` and `view-cost` together, and no other role has both. The Clinic Coordinator won't see prices. Business can name another role later |
| Q3 | Does an expired accreditation or contract stop bookings? | **No, it warns.** Blocking by date could stop all bookings overnight because of one missing date. The "not accredited" switch does block, and a person decides. Business and medical should confirm before go-live |
| Q4 | Attach the contract's file? | **Not yet.** Uploads aren't scanned for viruses yet, and a contract contains prices, so it needs its own access rule. The reference says where to find it |
| Q5 | Move affected appointments automatically? | **No.** A new time must suit the crew member, the joining date and the clinic. The page lists them and tells the requesters |
| Q6 | Do price or status changes need a second person? | **No.** Approved estimates are frozen, every change is in the history, and a price can start on a later date. Add it if finance asks |
| Q7 | Show clinic performance, such as turnaround or no-shows? | **Not in this module.** It belongs to Reports & Analytics, which can compare clinics properly |
| Q8 | Is 60 days the right warning time? | **Yes to start.** The other pages use 60 days too |
| Q9 | Edit packages, service types and coverage policies here? | **No.** They apply to every clinic, and a mistake changes every new request. They need their own design |
| Q10 | One list of public holidays for all clinics? | **Not now.** Clinics open on different holidays. A closure can cover a range of days, which handles most of it |

## 10. Parts

| Part | Delivers |
|---|---|
| **A1** | Rules: attention, affected appointments, price versions, contract dates; the migration; unit tests |
| **A2** | Directory, one clinic, calendar and appointments (reading); access log; the speed check; API and PostgreSQL tests |
| **B1** | Every change of clinic, schedule, contacts, prices and contracts; impact check; the notice (L-2, L-3) and grants (L-4) |
| **B2** | The directory page, the menu and the shortcut (L-1) |
| **C1** | One clinic: Overview, Schedule and Appointments, with editing |
| **C2** | Prices and Contracts |
| **D** | Full verification, in the browser too, and documentation |

## 11. Done when

What proves each one is in [section 17](#17-module-d-verification).

- [x] Each tile's number equals the rows it opens.
- [x] A slot shown as open here is open in Create Medical Request, and the other way round.
- [x] Closing a day with appointments shows the right number, needs the tick, and tells each requester once.
- [x] If somebody books in between, saving answers with the new number instead of going through.
- [x] No appointment is moved, cancelled or changed by any clinic change.
- [x] A new price changes no approved estimate, and applies to a request submitted on its first day.
- [x] Two versions of a price never overlap, also when two people save at once.
- [x] A viewer without `view-cost` finds no price, count of prices or `no-prices` in any answer or export.
- [x] A viewer sees a crew member's name only for requests they may open.
- [x] A new clinic can't be booked until it is accredited.
- [x] The time zone can't change while there are upcoming appointments.
- [x] An older version never overwrites a newer one.
- [x] Another company's clinics never appear.

## 12. Module A1 as built

| Where | What |
|---|---|
| `Domain/Clinics/ClinicContract.cs` | The contract, and `ClinicStatusChange` |
| `Clinic`, `ClinicAccreditation` | A version; the accreditation's number and last day |
| `Application/Clinics/ClinicAttention.cs` | Status and attention |
| `Application/Clinics/ClinicImpact.cs` | Which appointments a change affects, and which slots it overbooks |
| `Application/Clinics/ClinicScheduleRules.cs` | Hours, slots, capacity, closures, time zone |
| `Application/Clinics/ClinicContractRules.cs`, `ClinicPriceRules.cs` | Contracts and price versions |
| Migration `ClinicManagement`, `docs/operations/sql/clinic-management.sql` | Section 7. It only adds, can run twice, and can be taken back |

Nothing uses the rules yet, so the application behaves as before.

**Details settled while building**

- **Only newly affected appointments are asked about.** One that didn't fit before a change isn't counted again, but stays under `appointments-affected`.
- **The slots come from the same code as Create Medical Request**, so the two can't disagree.
- **A day has at most four opening periods**, and each must hold at least one slot.
- **A closure reaches at most two years ahead.** Days that are closed already keep their reason.
- **A price is at most 9,999,999.99.** An item's name and what it covers stay the same in every version; something else is a new item.
- **A single price beside a bundle is allowed.** An estimate uses it only when the bundle doesn't fit the request.
- **A contract runs at most 20 years.**
- **Overlaps are checked by the application, not the database,** as for clinic hours: a database rule would need an extension. Module B1 makes the check safe when two people save at once.

## 13. Module A2 as built

| Where | What |
|---|---|
| `Application/Clinics/ClinicDirectory.cs` | A clinic's row, the tiles, filters and order |
| `Application/Clinics/ClinicDirectoryQueries.cs`, `ClinicViews.cs`, `ClinicExport.cs` | The reads, their answers and the CSV file |
| `Infrastructure/Clinics/ClinicDirectoryStore.cs` | The queries |
| `Api/Controllers/ClinicsController.cs` | Every `GET` of section 6 |

There is no page yet, so users see no change.

**Details settled while building**

- **The booked share** counts the appointments still to come from today to 29 days ahead, on the clinic's clock, against the slots still to come. It can pass 100% when slots are overbooked. The tile's share uses only clinics on offer, but its number of appointments counts all of them.
- **The next open day** is looked for up to 90 days ahead, with the calculator of Create Medical Request. A clinic that isn't offered, or has no services, has none.
- **Without `view-cost`, `no-prices` isn't a known filter value** (400), so it can't be probed.
- **The tiles are kept for a minute**, separately for viewers with and without costs.
- **Appointments need `medical-requests.view` too** to name anybody. Without it, the answer only counts.
- **The export has no contact persons**, only the clinic's own address, phone and email. It needs `clinics.view`, like the list.
- **Nothing hides a past closure in the calendar**; the clinic's page lists those from today on.

**Speed:** with 200 clinics and 20,000 upcoming appointments, the list answers in 150 to 220 ms on the test database (target 500 ms).

## 14. Module B1 as built

| Where | What |
|---|---|
| `Application/Clinics/ClinicChanges.cs`, `ClinicChangeService.cs` | Every change of section 6, its input and its answer |
| `Application/Clinics/ClinicProposals.cs` | The clinic as it would be. Looking at a change and saving it both use it |
| `Infrastructure/Clinics/ClinicChangeStore.cs` | One transaction per change, with the clinic locked |
| `Api/Controllers/ClinicChangesController.cs`; `POST /{id}/impact` in `ClinicsController.cs` | The endpoints |
| `NotificationKind.AppointmentAffected` | The notice (L-2), written with the change |
| `DemoClinicSeeder`, `SystemRoles` | L-3 and L-4 |
| Migration `ClinicChangeKeys`, `docs/operations/sql/clinic-change-keys.sql` | One new table |

There is no page yet. Users see only the notice, and the Clinic Coordinator's two new permissions.

**Details settled while building**

- **One version for the whole clinic.** Changing a contact or a price also needs the clinic's version and gives a new one. Changes of one clinic wait for each other, so of two people saving at once, the second gets `stale-version`. Booking an appointment never waits for them.
- **Sending the same key again answers as before and adds nothing**, also when both arrive at once. The key belongs to the user, the clinic and what was sent; anything else with it is refused.
- **`PATCH` takes the whole card.** A field that is left out is emptied, or refused when it is required.
- **Every status change needs a reason**, switching a clinic on as well.
- **The tick:** the change sends `affectedAppointments` with the number the user agreed to. A different number is refused with the new one. When nothing is affected any more, it saves.
- **The notice goes to the requester**, as in the other notices of a request. Whoever makes the change isn't told about their own requests. It reads "An appointment no longer fits the clinic's calendar or services", because a removed service counts too.
- **Overbooked slots and open requests are only shown**, not asked about.
- **A closed day that has passed can't be opened again**; it stays in the history.
- **A service that is no longer active** can stay at a clinic that offers it, but can't be added.
- **An end date for a price is the first day without it**, like the start of a new price.
- **The demo seed** recognises an edited clinic by who last saved it. It finds clinics by name, so it adds a sample clinic again after somebody renamed it.

## 15. Module B2 as built

| Where | What |
|---|---|
| `features/clinic-management/ClinicsPage.tsx` | `/clinics`: the tiles, the filters, the list, the side panel and Add Clinic |
| `clinicQuery.ts` | The filters, order, page and open clinic, kept in the address |
| `AddClinicDialog.tsx`, `WeekHoursField.tsx` | Adding a clinic. The week's hours are a field of their own, for C1 to use again |
| `navigation.ts`, `QuickAccess.tsx` | The menu entry and the shortcut (L-1), for users with `clinics.view` |
| `GET /filters` | New: `addableServices`, every active service. `services` has only those that some clinic offers |

**Details settled while building**

- **No "Open Clinic" yet.** `/clinics/{id}` comes with C1, and the button with it.
- **Add Clinic** asks for the name, city, time zone, services and hours. The slot length and capacity start with the usual values. The address, phone, email, contacts and accreditations are added on the clinic's own page (C1).
- **A day that is ticked starts with the hours of the open day before it**, so a normal week takes a few clicks. A day has at most four periods.
- **After adding**, the filters are cleared and the new clinic's panel opens. It isn't accredited, so new requests aren't offered it.
- **When no answer comes, trying again adds the clinic once.** The dialog keeps its key until the server answers.
- **A tile replaces the other filters**, so its figure equals the rows it opens. Clicking it again removes it. The figures can be a minute behind the list, and the page says so.
- **"Prices missing"** is a filter and a badge only for users who may see costs.

## 16. Module C as built

C1 and C2 were delivered together: `/clinics/{id}` with the tabs Overview, Schedule, Appointments, Prices and Contracts.

| Where | What |
|---|---|
| `detail/ClinicPage.tsx` | The page and its tabs, each with an address. Edit buttons only with `clinics.manage`; the Prices tab only with `view-cost` |
| `detail/OverviewTab.tsx`, `OverviewDialogs.tsx` | Details, status and its history, accreditations, services, contacts |
| `detail/ScheduleTab.tsx`, `ScheduleDialogs.tsx`, `DayDetails.tsx` | The week's hours, the calendar with one day's slots, closures |
| `detail/AppointmentsTab.tsx` | Upcoming appointments. "Only those that no longer fit" is in the address |
| `detail/PricesTab.tsx`, `PriceDialogs.tsx` | The price now, the next one and the earlier ones; add, change from a date, stop offering, withdraw, offer again |
| `detail/ContractsTab.tsx` | Contracts, newest first; add, end early, call off |
| `detail/useClinicChange.ts`, `ChangeDialog.tsx`, `ImpactNotice.tsx` | What every dialog shares: the version, the key, the look at the appointments, the errors |
| `GET /{id}/prices` | New: `packages`, the active packages with what each includes, for Add Price |

**Details settled while building**

- **A dialog keeps the version from when it opened.** If the clinic changed in the meantime it can't be saved any more: the page behind shows the new state, and the dialog says to close and look again.
- **Hours, services and closures look at the appointments first.** With affected ones the change needs a tick that names their number. If the number changes before saving, the tick is cleared and the new number shown. Slots that only become overbooked need a second click.
- **When no answer comes, trying again saves once.** The dialog keeps its key until the server answers.
- **Changing the status** says how many open requests keep the clinic. That is information: nothing is moved.
- **Only what the server would accept is offered.** While a price waits, it can only be withdrawn; an item that ended can be offered again; a contract can't be ended in its last day.
- **Amounts are text from the field to the database.** "1,250.50" is sent as "1250.50"; anything unclear is sent as typed, and refused.
- **A renewal starts the day after the last contract**, so there is no gap by accident.
- **Only the Administrator can change prices today**, because no other role has both `clinics.manage` and `view-cost` (Q2).

## 17. Module D: verification

| Done when | Proved by |
|---|---|
| Tiles equal their rows | `TheDirectory_IsWhatWasCountedByHand` |
| The same open slots as Create Medical Request | `TheCalendar_IsTheOneOfCreateMedicalRequest`, every slot of a month; in the browser for a changed clinic |
| A closure shows the number, needs the tick, tells each requester once | `AClosure_AsksAboutTheAppointmentsItAffects_AndTellsTheirRequesters` |
| A booking in between is noticed | The same test, with an old number; the dialog in the browser |
| No appointment is moved | The same test; no change of a clinic writes to a request |
| A new price leaves approved estimates, and counts from its first day | `ANewClinicPrice_LeavesAnApprovedEstimate_AndCountsFromItsFirstDay` (new) |
| Price versions never overlap, also at once | `OfSeveralNewPricesAtOnce_OnlyOneIsSaved` (new), `ClinicPriceRulesTests` |
| No sign of prices without `view-cost` | `WithoutViewCost_NoAnswerOrExport_TellsAnythingAboutPrices`, `EveryChange_NeedsBothPermissions_AndPricesTheCostPermissionToo` |
| Names only on requests the viewer may open | `Appointments_NameTheOnesTheViewerMayOpen_AndCountTheRest` |
| Not bookable until accredited | `ANewClinic_StartsNotAccredited_AndTheSameKeyAddsItOnce`, `AClinicThatIsntAccredited_IsNeverOffered` |
| The time zone stays while appointments are to come | `TheTimeZone_CantChangeWhileAnAppointmentIsToCome`, `DetailsStatusAccreditationsAndContacts_AreSaved_WithTheirHistory` |
| An older version never overwrites | `AnOlderVersionOfAClinic_NeverOverwritesANewerOne`, `OfTwoPeopleAtOnce_OnlyOneChangesTheClinic` |
| Another company's clinics never appear | `OneClinic_HasItsDetails_AndNoOtherCompanySeesIt`, `AnotherCompanysClinic_CantBeChanged_NorItsKeysAnswered` |

**In the browser**, on a fictional clinic: as Clinic Coordinator every change on every tab except prices, each with missing and wrong input, a stale version and a phone-width look; as Medical Officer the same pages without any edit button, with the real price list.

**Checked with a stand-in instead of the real service:** the notice about affected appointments, because no demo clinic has upcoming appointments, and the price dialogs, because only the Administrator may change prices. The rules behind both run against PostgreSQL in the tests above.
