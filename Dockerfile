# syntax=docker/dockerfile:1.7

ARG DOTNET_VERSION=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION}-noble AS build
WORKDIR /src

COPY global.json Directory.Build.props ./
COPY DiveCenterManager.csproj packages.lock.json ./
COPY Database/Tools/DiveCenterManager.DatabaseTools.csproj Database/Tools/packages.lock.json Database/Tools/
RUN dotnet restore DiveCenterManager.csproj --locked-mode
RUN dotnet restore Database/Tools/DiveCenterManager.DatabaseTools.csproj --locked-mode

COPY . .
RUN dotnet publish DiveCenterManager.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false
RUN dotnet publish Database/Tools/DiveCenterManager.DatabaseTools.csproj \
    --configuration Release \
    --no-restore \
    --output /app/database-tool \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:${DOTNET_VERSION}-noble AS database-tool
WORKDIR /tool
COPY --from=build --chown=app:app /app/database-tool .
COPY --from=build --chown=app:app --chmod=0644 /src/Database/*.sql /database/
RUN chmod 0755 /database
USER app
ENTRYPOINT ["dotnet", "DiveCenterManager.DatabaseTools.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble AS final

RUN apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/divecenter/keys \
    && chown -R app:app /var/lib/divecenter

WORKDIR /app
COPY --from=build --chown=app:app /app/publish .

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080

USER app

HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD curl --fail --silent --show-error \
        --header "X-Forwarded-Proto: https" \
        http://127.0.0.1:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "DiveCenterManager.dll"]
