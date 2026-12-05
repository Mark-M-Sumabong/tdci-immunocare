# Create Medical Request, Module 4 — Shared wizard and form components

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Frontend only: generic components for multi-step forms. Nothing uses them yet; Module 5 builds the wizard page with them |
| **Depends on** | Nothing new (React, lucide-react icons, the design tokens in `index.css`) |
| **Contract** | [../architecture/medical-request-draft.md](../architecture/medical-request-draft.md) |
| **Next module** | 5: Create Medical Request wizard skeleton and route |

## 1. Purpose

Step 1 of Create Medical Request needs a stepper, a progress line, a footer with Save as Draft / Next, selectable cards (Request Type), pills (Priority), a server-side search box (Crew / Employee) and a remarks box with a counter. None of these existed, and none is specific to medical requests, so they are built once as shared components that any later wizard or form can use.

**Rules they follow:**
- They live in `frontend/src/components/` (ImmunoCare's folder for shared components; the task's `shared/components/` maps to it) and **import nothing from `features/`**.
- **Every visible or announced text is a prop.** English defaults exist only for small helper texts, so the feature can pass translations (i18next arrives in Module 6).
- **Keyboard and screen readers first:** native controls where possible, the WAI-ARIA patterns where not.

## 2. Components

### 2.1 Wizard (`components/wizard/`)

| Component | What it shows | Accessibility |
|---|---|---|
| `Stepper` | The numbered steps across the top; complete steps get a check mark. Steps already reached can be revisited when `onStepSelect` is given | `<nav aria-label>` with an ordered list; the current step has `aria-current="step"`; each step's state ("completed", "current step", "not started") is read out. Later steps can't be jumped to. On narrow screens only the current step's label stays visible |
| `WizardProgress` | "Step 1 of 5" and a progress bar, with an optional second line | `role="progressbar"` with `aria-valuetext` = the visible line, so screen readers hear "Step 1 of 5", not a bare percentage |
| `WizardFooter` | Cancel and Back on the left, a status line in the middle, a secondary action (Save as Draft) and the primary action (Next) on the right | All buttons are `type="button"`. A busy action shows a spinner and `aria-busy`, and every button is disabled while it runs, so two saves can't overlap. The status line is a polite live region ("Draft saved at 10:42") |

`wizardTypes.ts` holds `WizardStep`, `WizardStepState` and `WizardAction`.

### 2.2 Form (`components/form/`)

| Component | Use | Accessibility |
|---|---|---|
| `SelectableCardGroup` | One of a few options as cards with icon, title and description (Request Type) | **Native radio buttons**, visually hidden, inside the card labels: Tab enters the group at the chosen option, arrow keys move and choose, Space chooses. The group is a `fieldset` with `role="radiogroup"`, named by its legend, with `aria-required` and `aria-invalid`. The keyboard focus ring is drawn on the card |
| `PillRadioGroup` | One of a few short options as pills (Priority) | Same as above (both share `RadioGroupBase`) |
| `AsyncSearchSelect` | Find and choose one item from a server search (Crew / Employee) | The **WAI-ARIA combobox pattern**: focus stays in the input; Up/Down move through results (`aria-activedescendant`); Enter chooses; Escape closes and restores the chosen item's text. Result counts, "searching" and errors are announced through a status region |
| `TextareaWithCounter` | Multi-line text with a limit (Remarks, 500) | The counter is part of the field's description; screen readers hear the count only in the last 20 characters, to avoid noise |
| `FieldLabel`, `FieldMessages` | Label with required marker; hint and error | The asterisk is hidden from screen readers and replaced by "(required)" |

**Errors are announced through `aria-describedby`.** `useFieldIds()` gives each field stable ids, and `describedBy()` puts the error before the hint, so the error is read first when the control is focused. Controls with an error get `aria-invalid="true"` and a red border.

**AsyncSearchSelect details:**
- The `search(text, page, signal)` prop fetches one page; `{ items, hasMore }` comes back. The component knows nothing about the API.
- Searches wait 300 ms after the last keystroke (`debounceMs`). A newer search aborts the older one, so results can't arrive out of order.
- An empty box lists the first page (`minChars` = 0, as the crew lookup allows). "Show more results" loads the next page.
- Leaving the box without choosing restores the chosen item; the clear button (×) removes the choice.

## 3. Other changes

The button styles (`.button`, `.button--primary`, …) moved from `Dialog.css` to `components/buttons.css`, loaded once from `main.tsx`, because the wizard footer uses them too. They look the same.

## 4. Files

All paths are relative to `frontend/src/`.

| File | Role |
|---|---|
| `components/buttons.css` | Shared button styles (moved from `Dialog.css`) |
| `components/wizard/Stepper.tsx`, `WizardProgress.tsx`, `WizardFooter.tsx`, `wizardTypes.ts`, `wizard.css` | Wizard components |
| `components/form/SelectableCardGroup.tsx`, `PillRadioGroup.tsx`, `RadioGroupBase.tsx`, `radioGroup.ts`, `radioGroups.css` | Radio groups |
| `components/form/AsyncSearchSelect.tsx`, `AsyncSearchSelect.css` | Server-side search box |
| `components/form/TextareaWithCounter.tsx` | Text area with counter |
| `components/form/FieldMessages.tsx`, `fieldIds.ts`, `form.css` | Labels, hints, errors, ids and shared field styles |

## 5. Verification

- `npm run lint`, the type check and `npm run build` pass.
- The frontend has no test runner yet (planned in 13b), so behaviour is checked in the browser once Module 5 renders the components: keyboard-only use of each component, and a screen reader pass over the Step 1 form in Module 7.

## 6. Open points

- **No automated component tests** until the frontend has a test runner (13b). The keyboard behaviour above is the checklist for the manual test in Module 7.
- The stepper lets users go back to steps they have reached, never forward past them. Whether Step 1 must be saved before moving on is decided in Module 6.
