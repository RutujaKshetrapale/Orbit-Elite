FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY services/Orbit.BuildingBlocks/src/Orbit.BuildingBlocks/Orbit.BuildingBlocks.csproj services/Orbit.BuildingBlocks/src/Orbit.BuildingBlocks/
COPY services/AuditService/src/AuditService.Domain/AuditService.Domain.csproj services/AuditService/src/AuditService.Domain/
COPY services/AuditService/src/AuditService.Application/AuditService.Application.csproj services/AuditService/src/AuditService.Application/
COPY services/AuditService/src/AuditService.Infrastructure/AuditService.Infrastructure.csproj services/AuditService/src/AuditService.Infrastructure/
COPY services/AuditService/src/AuditService.Api/AuditService.Api.csproj services/AuditService/src/AuditService.Api/

RUN dotnet restore services/AuditService/src/AuditService.Api/AuditService.Api.csproj

COPY services/Orbit.BuildingBlocks/ services/Orbit.BuildingBlocks/
COPY services/AuditService/ services/AuditService/

RUN dotnet publish services/AuditService/src/AuditService.Api/AuditService.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish ./

USER $APP_UID
EXPOSE 5002 5102

ENTRYPOINT ["dotnet", "AuditService.Api.dll"]
