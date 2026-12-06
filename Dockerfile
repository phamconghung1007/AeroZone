FROM mcr.microsoft.com/dotnet/sdk:8.0.424-bookworm-slim@sha256:bb32ba3ba3ea36e38572d9d8db76fa15f7cbf722f3f886e06bca6d528bd4fba8 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props AeroZone.sln ./
COPY src/ ./src/
COPY tests/ ./tests/
RUN test "$(dotnet --version)" = "8.0.424" && dotnet restore AeroZone.sln --locked-mode --warnaserror
RUN dotnet publish src/AeroZone.Web/AeroZone.Web.csproj -c Release --no-restore --warnaserror -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0.34-bookworm-slim@sha256:dccacae9e0e103b5d3ba5fbe442dd8d3316b990cd8f2ec9be0a0ec9db0c0e520
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/ ./
RUN install -d -m 0700 -o "$APP_UID" /var/lib/aerozone/keys
EXPOSE 8443
USER $APP_UID
ENTRYPOINT ["dotnet", "AeroZone.Web.dll"]
