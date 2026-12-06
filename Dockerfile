FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restaurar primero, solo con los .csproj, para aprovechar la caché de capas.
COPY Facturacion.slnx ./
COPY src/Facturacion.Domain/*.csproj src/Facturacion.Domain/
COPY src/Facturacion.Application/*.csproj src/Facturacion.Application/
COPY src/Facturacion.Infrastructure/*.csproj src/Facturacion.Infrastructure/
COPY src/Facturacion.Api/*.csproj src/Facturacion.Api/
RUN dotnet restore src/Facturacion.Api/Facturacion.Api.csproj

COPY src/ src/
RUN dotnet publish src/Facturacion.Api/Facturacion.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
USER $APP_UID
ENTRYPOINT ["dotnet", "Facturacion.Api.dll"]
