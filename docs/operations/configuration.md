# API configuration

The settings each environment must give the API, and what the API checks when it starts. The checks were built in [platform hardening, Module 2](../architecture/platform-hardening.md) (section 2.2).

Settings come from `appsettings.json`, then `appsettings.{Environment}.json`, then environment variables. In an environment variable, `:` becomes `__`: for example `Authentication:Issuer` is `Authentication__Issuer`, and the first redirect address is `Authentication__SpaClient__RedirectUris__0`. Secrets come from the secret store, never from a file in the repository.

## 1. What the API checks at start-up

Before the API is built, `ConfigurationChecks` reads the settings below. If anything is wrong, the API stops with **one message listing every problem**. The message names each setting but never prints its value, because values can be secrets. The check runs for the web host and for the `--check-database`, `--seed-demo-data`, `--seed-demo-clinics`, `--seed-demo-costs` and `--create-user` commands, but not for `--migrate`, which needs only its connection string.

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

### 1.2 Development and Testing

Only the connection string is required. Addresses that are set must parse, and `http` is allowed. `appsettings.Development.json` sets `"AllowedHosts": "localhost"`, which the Vite dev proxy matches, because it forwards requests with `Host: localhost`.

### 1.3 Checked elsewhere (unchanged)

These checks stay where the settings are read, so every command gets them:
- `MedicalRequests:MinDaysBeforeJoining` and `Scheduling:MaxReschedules` must be 0 or more (Infrastructure).
- `Attachments:Storage:Provider` must be a known provider (Infrastructure).
- A certificate that is set but can't be read fails when it is loaded.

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
```

## 3. Before upgrading an existing environment

Releases from before 2026-12-21 started without `AllowedHosts` (it was `*`) and without `Authentication:Issuer`. Set both, and check the other rows of section 1.1, **before** deploying this version, or the new version stops at start-up with the list of what is missing.
