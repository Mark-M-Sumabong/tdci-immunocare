# API configuration

The settings each environment must give the API, and what the API checks when it starts. The checks were built in [platform hardening, Module 2](../architecture/platform-hardening.md) (section 2.2).

Settings come from `appsettings.json`, then `appsettings.{Environment}.json`, then environment variables. The environments are `Development` (a developer's machine), `Staging` and `Production` ([environments.md](../architecture/environments.md)); `Testing` is used only by the automated tests. In an environment variable, `:` becomes `__`: for example `Authentication:Issuer` is `Authentication__Issuer`, and the first redirect address is `Authentication__SpaClient__RedirectUris__0`. Secrets come from the secret store, never from a file in the repository.

## 1. What the API checks at start-up

Before the API is built, `ConfigurationChecks` reads the settings below. If anything is wrong, the API stops with **one message listing every problem**. The message names each setting but never prints its value, because values can be secrets. The check runs for the web host and for the `--check-database`, `--seed-demo-data`, `--seed-demo-clinics`, `--seed-demo-costs`, `--seed-demo-crew-records`, `--seed-demo-joinings`, `--seed-staging-fixtures`, `--rebuild-crew-profiles` and `--create-user` commands, but not for `--migrate`, which needs only its connection string.

### 1.1 Staging and production (any environment except Development and Testing)

| Setting | Rule | Why |
|---|---|---|
| `ConnectionStrings:ImmunoCare` | Set | The runtime account's connection ([database-accounts.md](database-accounts.md)) |
| `AllowedHosts` | Set, and not `*`. Host names separated by `;`; `*.example.com` is allowed | A request whose `Host` header isn't listed is refused with 400 |
| `Authentication:Issuer` | Set, an absolute `https` address, e.g. `https://immunocare.example.com/` | The token issuer is fixed, never taken from the request's address |
| `Authentication:SpaClient:RedirectUris` | At least one, each an absolute `https` address, e.g. `https://immunocare.example.com/auth/callback` | Without it nobody can sign in |
| `Authentication:SpaClient:PostLogoutRedirectUris` | Each an absolute `https` address (may be empty) | Where the browser may return after signing out |
| `Cors:AllowedOrigins` | Each an `https` origin with no path and no trailing `/`, e.g. `https://app.example.com`. May be empty | Empty is right when the API serves the frontend itself (one origin) |
| `Authentication:SigningCertificate:Base64`, `Authentication:EncryptionCertificate:Base64` | Set (with their `Password` when the `.pfx` has one) | Token signing and encryption certificates, from the secret store |
| `Attachments:Storage:Provider` | Not `InMemory` | In-memory files are lost when the API stops; that provider is for automated tests |
| `Attachments:Storage:LocalDisk:PersistentVolume` | `true` when the provider is `LocalDisk` | Set it only when `RootPath` is a mounted, encrypted volume that outlives the container and is shared by every instance. A container's own disk is wiped at every redeploy, which would lose clinical documents |

### 1.2 Development and Testing

Only the connection string is required. Addresses that are set must parse, and `http` is allowed. `appsettings.Development.json` sets `"AllowedHosts": "localhost"`, which the Vite dev proxy matches, because it forwards requests with `Host: localhost`.

### 1.3 Checked elsewhere (unchanged)

These checks stay where the settings are read, so every command gets them:
- `MedicalRequests:MinDaysBeforeJoining`, `Scheduling:MaxReschedules` and `Scheduling:MinRescheduleNoticeWorkingDays` (default 1), and `Reopen:WithinDays` (default 30), must be 0 or more (Infrastructure).
- `Clarifications:ResponseWorkingHours` (office hours to answer, default 9: one working day) and `Clarifications:MaxRounds` (questions about one request, default 3) must be 1 or more (Infrastructure).
- `Attachments:Storage:Provider` must be a known provider (Infrastructure).
- `Notifications:Dispatcher:PollSeconds` (default 10) and `Notifications:Dispatcher:MaxAgeHours` (default 72) must be 1 or more (Infrastructure). See [notifications.md](notifications.md).
- A certificate that is set but can't be read fails when it is loaded.

### 1.4 The settings files in the image

`appsettings.Staging.json` and `appsettings.Production.json` hold only values that are neither secret nor tied to a domain: log levels, an empty `Cors:AllowedOrigins` (the API serves the frontend from its own origin), and the attachment folder `/var/lib/immunocare/attachments`, where the platform mounts the volume. Everything else in section 1.1 comes from the platform: the domain (until it is chosen, environments.md Q2) and every secret. With only the files, the API refuses to start and lists exactly those settings; a test keeps it that way.

## 2. Example: environment variables for production

```text
ASPNETCORE_ENVIRONMENT=Production
AllowedHosts=immunocare.example.com
Authentication__Issuer=https://immunocare.example.com/
Authentication__SpaClient__RedirectUris__0=https://immunocare.example.com/auth/callback
Authentication__SpaClient__PostLogoutRedirectUris__0=https://immunocare.example.com/
ConnectionStrings__ImmunoCare=<from the secret store>
Authentication__SigningCertificate__Base64=<from the secret store>
Authentication__SigningCertificate__Password=<from the secret store>
Authentication__EncryptionCertificate__Base64=<from the secret store>
Authentication__EncryptionCertificate__Password=<from the secret store>
Attachments__Storage__LocalDisk__PersistentVolume=true
```

Staging uses the same names with its own values: `ASPNETCORE_ENVIRONMENT=Staging`, its own host name, its own database and its own certificates. Never share a secret between staging and production.

## 3. Before upgrading an existing environment

Releases from before 2026-12-22 didn't check the attachment storage. Mount a persistent, encrypted volume at the attachment folder and set `Attachments:Storage:LocalDisk:PersistentVolume=true` before deploying this version, or it stops at start-up.

Releases from before 2026-12-21 started without `AllowedHosts` (it was `*`) and without `Authentication:Issuer`. Set both, and check the other rows of section 1.1, **before** deploying this version, or the new version stops at start-up with the list of what is missing.
