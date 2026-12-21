## What and why

<!-- The module or fix, and the doc that describes it (docs/architecture/…). -->

## Checks

- [ ] CI is green (backend tests, migration check, vulnerable packages, frontend lint and build, container, CodeQL)
- [ ] New or changed migrations: the `migrations-sql` artifact was read
- [ ] Browser check done, or not needed (say which)

## Needs a human reviewer's eye

<!-- Tick what this change touches; any ticked box needs a review by someone other than the author. -->

- [ ] Permissions, roles or authentication
- [ ] Clinical data, documents or the access log
- [ ] Client (tenant) separation, `IgnoreQueryFilters()` or raw SQL
- [ ] Changes to existing behaviour (listed in the module's doc)
