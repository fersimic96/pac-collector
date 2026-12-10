# PAC Collector (.NET edition)

Servidor de captura de muestras para instrumentos PAC del laboratorio
(OptiDist, OptiFlash, OptiFuel, OptiPMD, OptiCPP, OptiFPP, OptiFZP, OptiMPP, OptiMVD).
Recibe por red (LIMS Ethernet), por consulta (TCP 8825) y por impresión (IPP y en crudo),
y guarda todo en una base SQLite.

Stack: .NET 10 LTS + ASP.NET Core Minimal API + SQLite +
React/TypeScript en el frontend. La interfaz se abre en el navegador del sistema.

## Estructura

```
src/
  PacCollector.Domain/          entidades, value objects, ports
  PacCollector.Application/     casos de uso, servicios
  PacCollector.Infrastructure/  red (tres conectores), base SQLite, archivos, plugins
  PacCollector.Api/             ASP.NET Core minimal API + Worker Service
  PacCollector.Shell/           lanzador: arranca la API y abre el navegador
  PacCollector.MockDevice/      pac-mock: simulador de equipos y laboratorio emulado
  PacCollector.Tools/           pac-tool: utilidades de línea de comandos

tests/
  PacCollector.Domain.Tests/
  PacCollector.Application.Tests/
  PacCollector.Infrastructure.Tests/
  PacCollector.Api.Tests/
  PacCollector.ParityTests/     compara outputs contra referencia
```

## Build

```bash
dotnet restore
dotnet build
dotnet test
```

## Deploy

Genera un único `.exe` self-contained con [Velopack](https://github.com/velopack/velopack).
Se arma con `scripts/build-installer.ps1`.

## Más documentación

- `documentacion/` — cada capa explicada en español (empezar por su `README.md`).
- `docs/protocols/` — los protocolos de los equipos.
- `../DOCKER.md` — cómo compilar, probar y correr todo dentro de Docker.
