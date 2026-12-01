# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Runs one already-published lab build (lab/out/<build>/publish). Built by lab.sh / lab.ps1.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG BUILD
WORKDIR /app
COPY out/${BUILD}/publish/ /app/
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_CLI_TELEMETRY_OPTOUT=1
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "LabApp.dll"]
