FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY services/Orbit.BuildingBlocks/src/Orbit.BuildingBlocks/Orbit.BuildingBlocks.csproj services/Orbit.BuildingBlocks/src/Orbit.BuildingBlocks/
COPY services/SupplierService/src/SupplierService.Domain/SupplierService.Domain.csproj services/SupplierService/src/SupplierService.Domain/
COPY services/SupplierService/src/SupplierService.Application/SupplierService.Application.csproj services/SupplierService/src/SupplierService.Application/
COPY services/SupplierService/src/SupplierService.Infrastructure/SupplierService.Infrastructure.csproj services/SupplierService/src/SupplierService.Infrastructure/
COPY services/SupplierService/src/SupplierService.Api/SupplierService.Api.csproj services/SupplierService/src/SupplierService.Api/

RUN dotnet restore services/SupplierService/src/SupplierService.Api/SupplierService.Api.csproj

COPY services/Orbit.BuildingBlocks/ services/Orbit.BuildingBlocks/
COPY services/SupplierService/ services/SupplierService/

RUN dotnet publish services/SupplierService/src/SupplierService.Api/SupplierService.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish ./

USER $APP_UID
EXPOSE 5001 5101

ENTRYPOINT ["dotnet", "SupplierService.Api.dll"]
