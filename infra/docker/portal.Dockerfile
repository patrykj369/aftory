# syntax=docker/dockerfile:1
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The customer portal (PSCP-103, docs/84 §6): stands on a public server, apart from Aftory. The image holds src/Portal,
# the one page visitors get, and nothing else of Aftory. Behind a TLS-inspecting proxy, pass its CA as the build secret
# "build_ca"; it never enters the image.
FROM node:22-alpine AS page
WORKDIR /src/src/Web
COPY src/Web/package.json src/Web/package-lock.json ./
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then export NODE_EXTRA_CA_CERTS=/run/secrets/build_ca; fi && \
    npm ci --no-fund --no-audit
COPY src/Web ./
COPY assets /src/assets
RUN npx vite build --config vite.viewer.config.ts

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Portal src/Portal
ARG AFTORY_VERSION=
ARG AFTORY_REVISION=
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then cp /run/secrets/build_ca /usr/local/share/ca-certificates/build-ca.crt && update-ca-certificates >/dev/null; fi && \
    dotnet publish src/Portal/Aftory.Portal.csproj -c Release -o /app /p:RestoreLockedMode=true /p:UseAppHost=false \
    ${AFTORY_VERSION:+/p:Version=$AFTORY_VERSION} ${AFTORY_REVISION:+/p:SourceRevisionId=$AFTORY_REVISION}

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Package fixes newer than the base image (PSCP-104, docs/92 §5); scripts/image-scan.sh checks the result.
RUN apt-get update -qq && apt-get upgrade -y -qq --no-install-recommends >/dev/null && rm -rf /var/lib/apt/lists/*
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ASPNETCORE_HTTP_PORTS=8080
WORKDIR /app
COPY --from=build /app .
COPY --from=page /src/src/Web/dist/customer-view/viewer.html /app/page/index.html
COPY LICENSE.md NOTICE.md /app/legal/
# Mount point for the volume; a new named volume inherits this ownership.
RUN mkdir -p /data && chown $APP_UID /data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Aftory.Portal.dll"]
