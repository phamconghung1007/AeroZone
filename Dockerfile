FROM mcr.microsoft.com/dotnet/sdk:8.0.424-bookworm-slim@sha256:bb32ba3ba3ea36e38572d9d8db76fa15f7cbf722f3f886e06bca6d528bd4fba8 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props AeroZone.sln ./
COPY src/ ./src/
COPY tests/ ./tests/
RUN test "$(dotnet --version)" = "8.0.424" && dotnet restore AeroZone.sln --locked-mode --warnaserror
RUN dotnet publish src/AeroZone.Web/AeroZone.Web.csproj -c Release --no-restore --warnaserror -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0.30-bookworm-slim@sha256:787c228ea85457bec43c8b084e6ac360b26ea43b5c2fcbe861f721f2e8670dd3
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/ ./
RUN install -d -m 0700 -o "$APP_UID" /var/lib/aerozone/keys
EXPOSE 8443
USER $APP_UID
ENTRYPOINT ["dotnet", "AeroZone.Web.dll"]
