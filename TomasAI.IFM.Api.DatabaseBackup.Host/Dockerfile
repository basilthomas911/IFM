# syntax=docker/dockerfile:1

ARG DOTNET_VERSION=11.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION}-resolute AS build
WORKDIR /src
COPY . .
RUN dotnet publish TomasAI.IFM.Api.DatabaseBackup.Host/TomasAI.IFM.Api.DatabaseBackup.Host.csproj \
    --configuration Release \
    --output /app/publish \
    --no-self-contained \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-resolute AS runtime
USER root
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install --yes --no-install-recommends \
        ca-certificates \
        curl \
        gnupg \
        locales \
    && install -d -m 0755 /usr/share/postgresql-common/pgdg \
    && curl --fail --silent --show-error https://www.postgresql.org/media/keys/ACCC4CF8.asc \
        --output /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
    && echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt resolute-pgdg main" \
        > /etc/apt/sources.list.d/pgdg.list \
    && apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install --yes --no-install-recommends \
        postgresql-17 \
    && localedef -i en_US -f UTF-8 en_US.UTF-8 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p \
        /opt/scylla-manager/bin \
        /var/lib/ifm/database-backup/journal \
        /var/lib/ifm/database-backup/online-vault \
        /var/lib/ifm/database-backup/offline-media \
        /var/lib/ifm/database-backup/postgresql \
        /var/lib/ifm/database-backup/scylla \
        /var/lib/ifm/database-restore/workspace \
        /var/lib/ifm/database-restore/postgresql \
        /var/lib/ifm/database-restore/scylla \
    && chown -R app:app /opt/scylla-manager /var/lib/ifm

WORKDIR /app
COPY --from=build --chown=app:app /app/publish .

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_ENVIRONMENT=Container \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080
VOLUME ["/var/lib/ifm/database-backup", "/var/lib/ifm/database-restore"]

USER app
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=6 \
    CMD curl --fail --silent --show-error http://127.0.0.1:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "TomasAI.IFM.Api.DatabaseBackup.Host.dll"]
