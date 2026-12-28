# syntax=docker/dockerfile:1
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# One build for the API (also used for "migrate" and "healthcheck") and the worker.
# Select with --build-arg PROJECT=Api|Worker. Behind a TLS-inspecting proxy, pass its CA as the build secret "build_ca"
# (scripts/release.sh: AFTORY_BUILD_CA_FILE); it is trusted only while restoring packages and never enters the image.
ARG PROJECT=Api

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Domain/Aftory.Domain.csproj src/Domain/packages.lock.json src/Domain/
COPY src/Infrastructure/Aftory.Infrastructure.csproj src/Infrastructure/packages.lock.json src/Infrastructure/
COPY src/${PROJECT}/Aftory.${PROJECT}.csproj src/${PROJECT}/packages.lock.json src/${PROJECT}/
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then cp /run/secrets/build_ca /usr/local/share/ca-certificates/build-ca.crt && update-ca-certificates >/dev/null; fi && \
    dotnet restore src/${PROJECT}/Aftory.${PROJECT}.csproj --locked-mode
COPY src/Domain src/Domain
COPY contracts/schemas/vendor contracts/schemas/vendor
COPY contracts/schemas/findings-import.v1.schema.json contracts/schemas/ingest-event.v1.schema.json contracts/schemas/common.v1.schema.json contracts/schemas/
COPY contracts/csv/columns.v1.json contracts/csv/columns.v1.json
COPY assets/wordmark/aftory-light.svg assets/wordmark/aftory-light.svg
COPY src/Infrastructure src/Infrastructure
COPY src/${PROJECT} src/${PROJECT}
COPY CHANGELOG.md ./
# Release builds carry the bundle's version and commit (scripts/release.sh, PSCP-081); a plain build keeps
# Directory.Build.props. The version shown in the application and recorded by migrate comes from here.
ARG AFTORY_VERSION=
ARG AFTORY_REVISION=
RUN dotnet publish src/${PROJECT}/Aftory.${PROJECT}.csproj -c Release --no-restore -o /app /p:UseAppHost=false \
    ${AFTORY_VERSION:+/p:Version=$AFTORY_VERSION} ${AFTORY_REVISION:+/p:SourceRevisionId=$AFTORY_REVISION}

# The programs people download from the application, one file for each platform, only in the API: aftory-measure for a
# customer's server (PSCP-164, docs/39) and aftory-connect for a developer's computer (PSCP-165, docs/107).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS tools
ARG PROJECT
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig LICENSE.md ./
COPY src/Observation src/Observation
COPY src/Measure src/Measure
COPY src/Emitter src/Emitter
COPY src/Collector src/Collector
COPY src/CollectorNode src/CollectorNode
COPY src/Connect src/Connect
ARG AFTORY_VERSION=
ARG AFTORY_REVISION=
RUN --mount=type=secret,id=build_ca,required=false \
    mkdir -p /tools && if [ "$PROJECT" != Api ]; then exit 0; fi && \
    if [ -s /run/secrets/build_ca ]; then cp /run/secrets/build_ca /usr/local/share/ca-certificates/build-ca.crt && update-ca-certificates >/dev/null; fi && \
    dotnet restore src/Measure/Aftory.Measure.csproj --locked-mode && \
    for platform in win-x64 win-x86 linux-x64; do \
      dotnet publish src/Measure/Aftory.Measure.csproj -c Release -r "$platform" --no-restore -o "/out/$platform" \
        ${AFTORY_VERSION:+/p:Version=$AFTORY_VERSION} ${AFTORY_REVISION:+/p:SourceRevisionId=$AFTORY_REVISION} || exit 1; \
    done && \
    dotnet restore src/Connect/Aftory.Connect.csproj --locked-mode && \
    for platform in win-x64 linux-x64; do \
      dotnet publish src/Connect/Aftory.Connect.csproj -c Release -r "$platform" --no-restore -o "/out/connect-$platform" \
        ${AFTORY_VERSION:+/p:Version=$AFTORY_VERSION} ${AFTORY_REVISION:+/p:SourceRevisionId=$AFTORY_REVISION} || exit 1; \
    done && \
    mv /out/connect-win-x64/aftory-connect.exe /tools/aftory-connect.exe && \
    mv /out/connect-linux-x64/aftory-connect /tools/aftory-connect && \
    mv /out/win-x64/aftory-measure.exe /tools/aftory-measure.exe && \
    mv /out/win-x86/aftory-measure.exe /tools/aftory-measure-x86.exe && \
    mv /out/linux-x64/aftory-measure /tools/aftory-measure && chmod 644 /tools/*

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Package fixes newer than the base image (PSCP-104, docs/92 §5); scripts/image-scan.sh checks the result.
RUN apt-get update -qq && apt-get upgrade -y -qq --no-install-recommends >/dev/null && rm -rf /var/lib/apt/lists/*
ARG PROJECT
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ASPNETCORE_HTTP_PORTS=8080 \
    AFTORY_ENTRY=Aftory.${PROJECT}.dll
WORKDIR /app
COPY --from=build /app .
COPY --from=tools /tools ./tools
COPY LICENSE.md NOTICE.md /app/legal/
# Mount point for the raw-document volume; a new named volume inherits this ownership.
RUN mkdir -p /data/raw && chown -R $APP_UID /data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$AFTORY_ENTRY\" \"$@\"", "--"]
