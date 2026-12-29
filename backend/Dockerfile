FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/WarehouseOrders.Api/WarehouseOrders.Api.csproj src/WarehouseOrders.Api/
RUN dotnet restore src/WarehouseOrders.Api/WarehouseOrders.Api.csproj
COPY src/ src/
RUN dotnet publish src/WarehouseOrders.Api/WarehouseOrders.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "WarehouseOrders.Api.dll"]
