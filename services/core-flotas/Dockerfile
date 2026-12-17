# core-flotas — servicio de plataforma (flotas, Epic #13316, HU #13340).
# Build context: services/   +   contexto con nombre «contracts» = contracts/proto
#   docker build -f services/core-flotas/Dockerfile --build-context contracts=contracts/proto services
#
# Solo copia lo que compila: su código, el SDK de plataforma y los tipos comunes de los contratos. Replica la estructura
# del repo bajo /services para que las ProjectReference relativas resuelvan igual que en local.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /services/core-flotas
COPY core-flotas/global.json core-flotas/Directory.Build.props core-flotas/Directory.Packages.props ./
COPY core-api/Directory.Build.props core-api/Directory.Packages.props /services/core-api/
COPY core-api/src/Flit.Platform.Sdk/ /services/core-api/src/Flit.Platform.Sdk/
COPY core-identity/Directory.Build.props core-identity/Directory.Packages.props /services/core-identity/
COPY core-identity/src/Flit.Platform.Grpc.Contracts/ /services/core-identity/src/Flit.Platform.Grpc.Contracts/
COPY core-identity/src/Flit.Identidad.Grpc.Contracts/ /services/core-identity/src/Flit.Identidad.Grpc.Contracts/
# F5: verificación en el RUNT, comparendos e impuesto por placa por gRPC.
COPY core-consultas/Directory.Build.props core-consultas/Directory.Packages.props /services/core-consultas/
COPY core-consultas/src/Flit.Consultas.Grpc.Contracts/ /services/core-consultas/src/Flit.Consultas.Grpc.Contracts/
COPY core-comparendos/Directory.Build.props core-comparendos/Directory.Packages.props /services/core-comparendos/
COPY core-comparendos/src/Flit.Comparendos.Grpc.Contracts/ /services/core-comparendos/src/Flit.Comparendos.Grpc.Contracts/
COPY core-impuestos/Directory.Build.props core-impuestos/Directory.Packages.props /services/core-impuestos/
COPY core-impuestos/src/Flit.Impuestos.Grpc.Contracts/ /services/core-impuestos/src/Flit.Impuestos.Grpc.Contracts/
COPY --from=contracts . /contracts/proto/
COPY core-flotas/src/ ./src/
RUN dotnet publish src/Flit.Flotas.Api/Flit.Flotas.Api.csproj \
    -c Release -o /app /p:PublishAot=false /p:IsAotCompatible=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s \
  CMD wget -qO- http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "Flit.Flotas.Api.dll"]
