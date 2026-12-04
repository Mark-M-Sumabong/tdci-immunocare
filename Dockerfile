# syntax=docker/dockerfile:1
# One image for any cloud (AWS App Runner/ECS, Azure App Service/Container Apps) or on-premises:
# the API serves the built React app from wwwroot, so there is one origin and no CORS in production.
# Configuration comes only from environment variables (ConnectionStrings__ImmunoCare, OTEL_*, ...);
# no secrets are baked into the image.

# ---- 1. Frontend build -------------------------------------------------------------------------
FROM node:24-alpine AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# ---- 2. Backend publish ------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
# Project files first, so the restore layer is cached until a dependency changes.
COPY backend/src/ImmunoCare.Api/ImmunoCare.Api.csproj backend/src/ImmunoCare.Api/
COPY backend/src/ImmunoCare.Application/ImmunoCare.Application.csproj backend/src/ImmunoCare.Application/
COPY backend/src/ImmunoCare.Domain/ImmunoCare.Domain.csproj backend/src/ImmunoCare.Domain/
COPY backend/src/ImmunoCare.Infrastructure/ImmunoCare.Infrastructure.csproj backend/src/ImmunoCare.Infrastructure/
RUN dotnet restore backend/src/ImmunoCare.Api/ImmunoCare.Api.csproj
COPY backend/src/ backend/src/
RUN dotnet publish backend/src/ImmunoCare.Api/ImmunoCare.Api.csproj \
    --configuration Release --no-restore --output /app /p:UseAppHost=false

# ---- 3. Runtime --------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=backend /app ./
COPY --from=frontend /src/frontend/dist ./wwwroot

# Plain HTTP inside the container; TLS ends at the cloud load balancer, which forwards the original
# scheme and client address in X-Forwarded-* headers.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    Logging__Console__FormatterName=json

# Non-root user provided by the .NET base image.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ImmunoCare.Api.dll"]
