# syntax=docker/dockerfile:1
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The owner's shop (PSCP-114, docs/110): stands on the owner's server, apart from Aftory, and is not part of a release.
# Behind a TLS-inspecting proxy, pass its CA as the build secret "build_ca"; it never enters the image.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Domain src/Domain
COPY src/Shop src/Shop
COPY legal legal
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then cp /run/secrets/build_ca /usr/local/share/ca-certificates/build-ca.crt && update-ca-certificates >/dev/null; fi && \
    dotnet publish src/Shop/Aftory.Shop.csproj -c Release -o /app /p:RestoreLockedMode=true /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Package fixes newer than the base image (PSCP-104, docs/92 §5).
RUN apt-get update -qq && apt-get upgrade -y -qq --no-install-recommends >/dev/null && rm -rf /var/lib/apt/lists/*
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ASPNETCORE_HTTP_PORTS=8080
WORKDIR /app
COPY --from=build /app .
COPY LICENSE.md NOTICE.md /app/legal/
# Mount point for the volume; a new named volume inherits this ownership.
RUN mkdir -p /data && chown $APP_UID /data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Aftory.Shop.dll"]
