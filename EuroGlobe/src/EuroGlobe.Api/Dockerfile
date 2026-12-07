# The API image for docker-compose.local.yml and docker-compose.supabase.yml (build context: EuroGlobe/).
# Visual Studio's Docker Compose project runs Debug builds on the "base" stage with the app mounted in (Fast mode).
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
USER $APP_UID
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY src/ src/
RUN dotnet publish src/EuroGlobe.Api/EuroGlobe.Api.csproj -c Release -o /app

FROM base AS final
COPY --from=build /app .
ENTRYPOINT ["dotnet", "EuroGlobe.Api.dll"]
