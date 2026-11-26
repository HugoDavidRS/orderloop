# Imagen de cualquiera de los tres servicios:
#   docker build --build-arg SERVICE=Orders -t orderloop-orders .
# SERVICE es Orders, Inventory o Payments.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SERVICE
WORKDIR /src

# Primero solo lo necesario para restaurar paquetes, para aprovechar la caché de capas.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BuildingBlocks/OrderLoop.Contracts/*.csproj src/BuildingBlocks/OrderLoop.Contracts/
COPY src/BuildingBlocks/OrderLoop.Messaging/*.csproj src/BuildingBlocks/OrderLoop.Messaging/
COPY src/BuildingBlocks/OrderLoop.ServiceDefaults/*.csproj src/BuildingBlocks/OrderLoop.ServiceDefaults/
COPY src/${SERVICE}/OrderLoop.${SERVICE}.Api/*.csproj src/${SERVICE}/OrderLoop.${SERVICE}.Api/
RUN dotnet restore src/${SERVICE}/OrderLoop.${SERVICE}.Api

COPY src/ src/
RUN dotnet publish src/${SERVICE}/OrderLoop.${SERVICE}.Api -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG SERVICE
ENV APP_DLL=OrderLoop.${SERVICE}.Api.dll
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["/bin/sh", "-c", "exec dotnet \"$APP_DLL\""]
