# Module 9 — Cloud-Ready Foundation

| | |
|---|---|
| **Status** | Built, awaiting review |
| **Scope** | Backend hosting, container image, CI. The dashboard looks and calculates exactly as before. |
| **Depends on** | [Module 8](module-08-database-standards-clients.md) |
| **Next module** | [10a: Authentication (backend)](module-10a-authentication-backend.md) |

## 1. Purpose

ImmunoCare may move to AWS or Azure later. The cloud has not been chosen yet, so Module 9 uses **open standards that both clouds support** and no cloud-specific code or SDKs. Choosing a cloud later means changing configuration, not code.

| Concern | Standard used | Why |
|---|---|---|
| Packaging | One Docker (OCI) container image | Runs unchanged on AWS, Azure or on-premises |
| Health | HTTP liveness and readiness probes | What every load balancer and container platform calls |
| Observability | OpenTelemetry (OTLP) | Both AWS and Azure accept it; no vendor SDK in the code |
| Configuration | Environment variables | Filled by AWS Secrets Manager or Azure Key Vault at deploy time |
| Login (Module 10) | OpenID Connect / JWT | Lets us move to Microsoft Entra ID or Amazon Cognito later without rewriting the API |

## 2. What was added

### Health probes

| Path | Answers | Touches the database | Used by |
|---|---|---|---|
| `/health/live` | Is the process running? | No | The platform restarts the container if this fails |
| `/health/ready` | Can it serve requests? | Yes (5-second limit) | The load balancer sends traffic only to ready instances |
| `/api/health` | Unchanged from Module 1 | No | The frontend's "API online" badge |

The probes answer only `Healthy` or `Unhealthy` (HTTP 503). The reason is written to the server log, never to the response. Liveness deliberately ignores the database: if the database goes down, the platform should stop sending traffic, not restart healthy containers in a loop.

### One container: the API serves the frontend

In production the built React app is copied into the API's `wwwroot` folder, and the API serves it:

- **One address** for the app and the API: no CORS, no second web server, the same layout on every cloud.
- **Deep links work:** any path that is not a file, `/api/…` or `/health/…` returns the app, so refreshing `/crew/123` works.
- **Unknown API paths stay JSON:** `/api/does-not-exist` returns a problem-details 404, never the app's HTML.
- **Caching:** files in `/assets` have fingerprinted names and are cached for a year; `index.html` is always revalidated, so a new release shows up immediately.

In development nothing changes: Vite still serves the frontend on port 5174, and `wwwroot` does not exist.

### Security headers (every response)

| Header | Value | Protects against |
|---|---|---|
| `Content-Security-Policy` | Only this site's own scripts, styles, images and API calls; no framing | Injected scripts (XSS), clickjacking |
| `X-Frame-Options` | `DENY` | Clickjacking (older browsers) |
| `X-Content-Type-Options` | `nosniff` | Files being run as a different type |
| `Referrer-Policy` | `no-referrer` | Page addresses leaking to other sites |
| `Permissions-Policy` | Camera, microphone and location off | Unwanted device access |
| `Strict-Transport-Security` | 30 days, outside Development, over HTTPS | Downgrade to plain HTTP |

The policy was checked in a browser: the whole dashboard renders under it with no violations. When the login (Module 10) or a CDN is added, the policy is extended in one place, [SecurityHeaders.cs](../../backend/src/ImmunoCare.Api/Hosting/SecurityHeaders.cs).

### Observability (OpenTelemetry)

- **Traces:** each HTTP request, outgoing HTTP call and SQL command, linked together. The `traceId` in error responses (Module 8) matches the trace.
- **Metrics:** request rate, duration and errors; database connection pool and command metrics.
- **Logs:** sent through OpenTelemetry too; in the container they are also written as JSON lines to the console.
- **Nothing is sent anywhere by default.** Export starts only when the standard `OTEL_EXPORTER_OTLP_ENDPOINT` variable is set.
- **No sensitive data in traces:** SQL statements are recorded without parameter values, so crew names and medical details never appear. Health probes are not traced, to avoid noise.

### Container image ([Dockerfile](../../Dockerfile))

Three stages: build the frontend (Node 24), publish the API (.NET 10 SDK), then a small runtime image (ASP.NET 10) that holds only the published API and the built frontend.

- Runs as a **non-root** user, on plain HTTP port **8080**. TLS ends at the cloud load balancer, which passes the original scheme in `X-Forwarded-*` headers.
- **No secrets in the image.** The connection string comes from `ConnectionStrings__ImmunoCare` at run time.
- [.dockerignore](../../.dockerignore) keeps build output, `node_modules`, `.env` files, tests and docs out of the build.
- **CI** has a new "Container image" job that builds the image on every push and pull request. Nothing is pushed to a registry yet.

## 3. Moving to AWS or Azure later

| Need | AWS | Azure |
|---|---|---|
| Run the container | App Runner or ECS Fargate | App Service (containers) or Container Apps |
| Image registry | ECR | Azure Container Registry |
| PostgreSQL | RDS or Aurora PostgreSQL | Azure Database for PostgreSQL (Flexible Server) |
| Secrets (connection string) | Secrets Manager | Key Vault |
| Health probes | Target group health check → `/health/ready` | Health check / readiness probe → `/health/ready` |
| Traces, metrics, logs | ADOT collector → CloudWatch and X-Ray | Azure Monitor OpenTelemetry (OTLP) → Application Insights |
| Login (optional, later) | Amazon Cognito (OIDC) | Microsoft Entra ID (OIDC) |

Steps when the cloud is chosen: push the image to the registry, create the database and run the migrations (Module 13), store the connection string as a secret, deploy the container with the probe paths above, and set `OTEL_EXPORTER_OTLP_ENDPOINT`.

## 4. Settings

| Variable | Purpose | Set in |
|---|---|---|
| `ConnectionStrings__ImmunoCare` | Database connection | Secret store (never in the image or the repository) |
| `Authentication__SigningCertificate__Base64`/`__Password`, `Authentication__EncryptionCertificate__Base64`/`__Password` | Token certificates (added in [Module 10a](module-10a-authentication-backend.md)); required outside Development | Secret store |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Where to send telemetry; unset = nothing is sent | Deployment |
| `OTEL_RESOURCE_ATTRIBUTES` | Optional labels, for example `deployment.environment=staging` | Deployment |
| `ASPNETCORE_ENVIRONMENT` | `Production` by default in the image | Deployment |
| `ASPNETCORE_HTTP_PORTS`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED`, JSON logging | Already set in the image | Dockerfile |

## 5. Files

| File | Purpose |
|---|---|
| `backend/src/ImmunoCare.Api/Hosting/HealthEndpoints.cs` | Liveness and readiness probes |
| `backend/src/ImmunoCare.Api/Hosting/Telemetry.cs` | OpenTelemetry setup and the optional OTLP export |
| `backend/src/ImmunoCare.Api/Hosting/SecurityHeaders.cs` | Security headers and the content security policy |
| `backend/src/ImmunoCare.Api/Hosting/FrontendHosting.cs` | Serving the built frontend, caching, deep links |
| `backend/src/ImmunoCare.Infrastructure/Observability/InfrastructureTelemetry.cs` | Database tracing and metrics (keeps Npgsql out of the Api) |
| `backend/src/ImmunoCare.Api/Program.cs` | Wires the above in |
| `Dockerfile`, `.dockerignore` | Production image |
| `.github/workflows/ci.yml` | New container image job |
| `backend/tests/ImmunoCare.IntegrationTests/CloudHostingTests.cs` | 8 new tests |

New packages: `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Exporter.OpenTelemetryProtocol` (1.21.0) and `Npgsql.OpenTelemetry` (10.0.3, matching Npgsql).

## 6. How it was tested

- **58 automated tests pass** (8 new): liveness stays healthy with the database down; readiness is healthy or a detail-free 503; security headers on API, probe and error responses; with a bundled frontend, the app, deep links, cached assets and JSON API 404s.
- **Production-like run without Docker:** the API was published in Release, the built frontend copied into `wwwroot`, and it was run as `Production` on port 8080 with the real database. Checked: the app, assets, deep links, both probes, security headers, HSTS behind a forwarded HTTPS request, `/api/dashboard` returning 403 "No client selected" (correct: there is no login yet in Production), and problem-JSON 404s.
- **Browser check:** the same build, run once in Development so the DEMO client is selected, renders the full dashboard under the content security policy with no violations and the same figures as before (1,248 crew, 96.6% compliance, 4.2-day TAT).
- **Not run locally:** `docker build`. Docker is not installed on this machine, so the new CI job is the first real build of the image.

## 7. Known limits

| Limit | Planned |
|---|---|
| ~~In Production the dashboard shows "HTTP 403" until users can sign in.~~ | Done: [10a](module-10a-authentication-backend.md) and [10b](module-10b-authentication-frontend.md) |
| `AllowedHosts` is still `*`; set the real domain per environment. | When the cloud is chosen |
| No alerts yet on error rate or latency. | When the cloud and its monitoring are chosen |
| The image is built but not pushed or deployed anywhere. | Module 13 (deployment stages) |
| Database migrations are not applied by the container. | Module 13 (separate migration step and database users) |
