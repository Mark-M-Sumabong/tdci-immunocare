# Application architecture

Synapse ImmunoCare follows the TDC Platform layout: a layered monolith with a
separately built React frontend.

```text
Browser ──► Vite dev server (http://localhost:5174)
              │  same-origin /api proxy
              ▼
           ImmunoCare.Api (https://localhost:7396)
              │  controllers, contracts, composition root
              ▼
           ImmunoCare.Application ──► ImmunoCare.Domain
              ▲  abstractions (interfaces)
              │  implemented by
           ImmunoCare.Infrastructure ──► PostgreSQL
                 EF Core DbContext + shared NpgsqlDataSource (Dapper)
```

## Layers

| Project | Owns | May reference |
| --- | --- | --- |
| Domain | Entities, value objects, domain rules | nothing |
| Application | Use cases and the interfaces they need (e.g. `IDatabaseConnectivityCheck`) | Domain |
| Infrastructure | EF Core, Npgsql, Dapper, file storage, external services | Application, Domain |
| Api | HTTP endpoints, request/response contracts, DI wiring, configuration | Application, Infrastructure |

Domain and Application never reference a persistence provider.

## Persistence

- A single `NpgsqlDataSource` singleton is built from `ConnectionStrings:ImmunoCare`.
  It is created lazily, so the API (and its tests) start without database configuration.
- `ImmunoCareDbContext` uses that data source. Entity configurations in the
  Infrastructure assembly are applied automatically.
- Dapper queries open connections from the same data source.
- Migrations are created with the repository-local `dotnet-ef` tool and applied deliberately,
  never automatically at startup.

## Configuration and secrets

- Development credentials live in .NET User Secrets (`UserSecretsId` in `ImmunoCare.Api.csproj`).
- Allowed CORS origins come from `Cors:AllowedOrigins` (Development: `http://localhost:5174`).
- Integration tests run in the `Testing` environment so User Secrets are never loaded.
