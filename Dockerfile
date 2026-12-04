# syntax=docker/dockerfile:1
#
# Imagen de PAC Collector: backend .NET + pantalla React, en un solo contenedor.
#
# Las versiones de las tres imagenes base estan fijadas aca. Para actualizarlas,
# cambiar estos tres valores y volver a construir.
#   Node   -> compila la pantalla
#   SDK    -> compila el backend (tiene que coincidir con backend/global.json)
#   ASP.NET-> lo unico que queda en la imagen final
ARG NODE_VERSION=22.23.5
ARG DOTNET_SDK_VERSION=10.0.404
ARG ASPNET_VERSION=10.0.15
ARG PNPM_VERSION=9.15.9

# ── Etapa 1: compilar la pantalla ─────────────────────────────────────────────
FROM node:${NODE_VERSION}-bookworm-slim AS frontend-src
ARG PNPM_VERSION
WORKDIR /src/frontend
RUN npm install --global pnpm@${PNPM_VERSION}

# primero solo la lista de dependencias: si no cambia, Docker reutiliza la instalacion.
# --frozen-lockfile: instala exactamente lo que dice pnpm-lock.yaml, o falla.
COPY frontend/package.json frontend/pnpm-lock.yaml ./
RUN pnpm install --frozen-lockfile

COPY frontend/ ./

# ── Etapa opcional: revisar tipos y correr los tests de la pantalla ───────────
#   docker build --target frontend-test .
FROM frontend-src AS frontend-test
RUN pnpm exec tsc --noEmit && pnpm exec vitest run

FROM frontend-src AS frontend
RUN pnpm build

# ── Etapa 2: restaurar y compilar el backend ──────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_SDK_VERSION} AS build
WORKDIR /src/backend

# primero solo los archivos de proyecto y de versiones.
# --locked-mode: usa exactamente las versiones de packages.lock.json, o falla.
COPY backend/global.json backend/Directory.Build.props ./
COPY backend/src/PacCollector.Domain/PacCollector.Domain.csproj backend/src/PacCollector.Domain/packages.lock.json src/PacCollector.Domain/
COPY backend/src/PacCollector.Application/PacCollector.Application.csproj backend/src/PacCollector.Application/packages.lock.json src/PacCollector.Application/
COPY backend/src/PacCollector.Infrastructure/PacCollector.Infrastructure.csproj backend/src/PacCollector.Infrastructure/packages.lock.json src/PacCollector.Infrastructure/
COPY backend/src/PacCollector.Api/PacCollector.Api.csproj backend/src/PacCollector.Api/packages.lock.json src/PacCollector.Api/
RUN dotnet restore src/PacCollector.Api/PacCollector.Api.csproj --locked-mode

COPY backend/src/PacCollector.Domain/ src/PacCollector.Domain/
COPY backend/src/PacCollector.Application/ src/PacCollector.Application/
COPY backend/src/PacCollector.Infrastructure/ src/PacCollector.Infrastructure/
COPY backend/src/PacCollector.Api/ src/PacCollector.Api/
RUN dotnet publish src/PacCollector.Api/PacCollector.Api.csproj \
        --configuration Release --no-restore --output /app

# ── Etapa opcional: correr los tests dentro de Docker ─────────────────────────
#   docker build --target test .
FROM build AS test
COPY backend/PacCollector.slnx ./
COPY backend/src/ src/
COPY backend/tests/ tests/
# el contrato de avisos que comparten backend y frontend (lo lee un test de cada lado)
COPY frontend/src/domain/events/events.contract.json /src/frontend/src/domain/events/events.contract.json
RUN dotnet test PacCollector.slnx --configuration Release

# ── Etapa opcional: el emulador de equipos (pac-mock) ─────────────────────────
# Hace de equipo para probar el programa sin ir al laboratorio. La usa
# docker-compose.emulador.yml. Va antes de la etapa final para que "docker build ."
# siga construyendo el programa.
FROM build AS emulador-build
COPY backend/src/PacCollector.MockDevice/ src/PacCollector.MockDevice/
RUN dotnet publish src/PacCollector.MockDevice/PacCollector.MockDevice.csproj         --configuration Release --output /emulador

FROM mcr.microsoft.com/dotnet/aspnet:${ASPNET_VERSION} AS emulador
WORKDIR /emulador
COPY --from=emulador-build /emulador ./
# la misma hora local que el programa: los equipos informan la hora de su reloj
ENV TZ=America/Argentina/Buenos_Aires
# 5185/tcp el panel del emulador
EXPOSE 5185/tcp
USER app
ENTRYPOINT ["dotnet", "pac-mock.dll", "lab"]

# ── Etapa final: lo que se ejecuta ────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:${ASPNET_VERSION} AS runtime
WORKDIR /app

COPY --from=build /app ./
COPY --from=frontend /src/frontend/dist ./wwwroot

# /data guarda todo lo que el programa escribe: configuracion, equipos, plugins
# del usuario, resultados y registros. /export es para las carpetas de exportacion.
RUN mkdir -p /data /export && chown -R app:app /data /export

# PAC_COLLECTOR_HTTP_URL: adentro del contenedor hay que escuchar en 0.0.0.0;
#   quien decide desde donde se entra es el "ports" de docker-compose.yml.
# TZ: la hora local, para que "muestras de hoy" y los registros no queden en UTC.
# PAC_COLLECTOR_EXPORT_DIR: la carpeta que se comparte con la PC (docker-compose.yml la
# monta ahi). Las carpetas destino de los equipos tienen que quedar adentro de ella.
ENV PAC_COLLECTOR_DATA_DIR=/data \
    PAC_COLLECTOR_EXPORT_DIR=/export \
    PAC_COLLECTOR_HTTP_URL=http://0.0.0.0:5174 \
    TZ=America/Argentina/Buenos_Aires \
    DOTNET_gcServer=0 \
    ASPNETCORE_HTTP_PORTS=
# ASPNETCORE_HTTP_PORTS vacio: la imagen base lo trae en 8080 y, como el puerto lo fija
# PAC_COLLECTOR_HTTP_URL, en cada arranque quedaba un aviso en el registro por la diferencia.

VOLUME ["/data"]

# 5174/tcp pantalla y API · 3000/udp aviso de los equipos · 9980/tcp resultados
# · 631/tcp recepcion por impresion
EXPOSE 5174/tcp 3000/udp 9980/tcp 631/tcp

USER app

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/5174 && printf "GET /api/health HTTP/1.0\r\nHost: localhost\r\n\r\n" >&3 && head -n 1 <&3 | grep -q " 200 "'

# se ejecuta el binario propio (no "dotnet X.dll"): el programa busca la carpeta
# wwwroot al lado de su ejecutable
ENTRYPOINT ["./PacCollector.Api"]
