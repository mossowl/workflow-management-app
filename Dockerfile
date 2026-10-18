# Base images are pinned by tag and digest; see docs/decisions/0001-toolchain-pins.md.
# Stages are ordered so the classic builder (no buildx on this host) builds only what a target needs.

FROM node:24.21.0-bookworm-slim@sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20 AS node

# dev: .NET SDK plus the Node binary from the pinned Node image, so one service builds both halves.
FROM mcr.microsoft.com/dotnet/sdk:10.0.401-noble@sha256:e70cdb7f80b0348f5cb85f19a8f670fca061f033d57eed12fa003d58b0e06317 AS dev
COPY --from=node /usr/local/bin/node /usr/local/bin/node
COPY --from=node /usr/local/lib/node_modules /usr/local/lib/node_modules
RUN ln -s ../lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm \
 && ln -s ../lib/node_modules/npm/bin/npx-cli.js /usr/local/bin/npx \
 && mkdir -p /home/dev /cache/nuget /cache/npm \
 && chmod 1777 /home/dev /cache /cache/nuget /cache/npm
# Writable by any host UID; the caches are backed by named volumes in compose.yaml.
ENV HOME=/home/dev \
    DOTNET_CLI_HOME=/home/dev \
    NUGET_PACKAGES=/cache/nuget \
    npm_config_cache=/cache/npm \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    MSBUILDDISABLENODEREUSE=1
WORKDIR /workspace

FROM node AS frontend-build
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY contracts/ /src/contracts/
COPY frontend/ ./
RUN npm run build

FROM dev AS backend-build
WORKDIR /src
COPY .config/ .config/
COPY Directory.Build.props Directory.Packages.props WorkflowApp.sln ./
COPY backend/Api/Api.csproj backend/Api/packages.lock.json backend/Api/
COPY backend/Application/Application.csproj backend/Application/packages.lock.json backend/Application/
COPY backend/Persistence/Persistence.csproj backend/Persistence/packages.lock.json backend/Persistence/
COPY backend/Notifications/Notifications.csproj backend/Notifications/packages.lock.json backend/Notifications/
# The linux-x64 restore caches the runtime pack the self-contained migrations bundle needs.
RUN dotnet restore backend/Api/Api.csproj --locked-mode \
 && dotnet restore backend/Persistence/Persistence.csproj -r linux-x64 \
 && dotnet tool restore
COPY backend/ backend/
RUN dotnet publish backend/Api/Api.csproj -c Release --no-restore -o /out

# runtime: one image serves the API, the built SPA, the worker and the operator CLI.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.12-noble@sha256:222759b391a1aaf241166672c8f99b2d4ada452e7b5319f3c6e8f265a37b5ad4 AS runtime
WORKDIR /app
COPY --from=backend-build /out ./
COPY --from=frontend-build /src/frontend/dist ./wwwroot/
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --start-interval=2s --retries=3 \
  CMD ["dotnet", "WorkflowApp.Api.dll", "healthcheck"]
ENTRYPOINT ["dotnet", "WorkflowApp.Api.dll"]

FROM backend-build AS migrations-build
RUN dotnet ef migrations bundle --project backend/Persistence --startup-project backend/Persistence \
      --configuration Release --self-contained -r linux-x64 -o /bundle/efbundle

# migrator: the self-contained EF migrations bundle, run once per deployment before the app starts.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0.12-noble@sha256:12dd273c196e92aa91542749b8df0996f497f812811abba9e6613b484f681dd0 AS migrator
WORKDIR /migrator
COPY --from=migrations-build /bundle/efbundle ./efbundle
ENTRYPOINT ["/migrator/efbundle"]
