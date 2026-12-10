# PAC Collector en Docker

Todo el programa (backend .NET y pantalla React) corre en un solo contenedor.
La imagen se construye siempre igual, porque cada versión está fijada.

## Uso

Desde esta carpeta, con Docker Desktop abierto:

```
docker compose up --build -d      construir y arrancar
docker compose logs -f            ver los registros
docker compose down               detener (los datos quedan guardados)
```

La pantalla queda en <http://127.0.0.1:5174>, solo desde esta PC.

## Carpetas de esta PC

| Carpeta | Qué queda ahí | Cómo se cambia |
|---|---|---|
| `export` | Los archivos que bajan a la carpeta de cada equipo. En la pantalla se escriben como `/export/...` | Variable `PAC_EXPORT_DIR` |
| `logs` | Los registros del programa: un archivo por día, `pac-collector-AAAAMMDD.log` | Variable `PAC_LOGS_DIR` |

Las dos están al lado de `docker-compose.yml` y se crean solas al arrancar.

El programa conserva los últimos 30 archivos de registro y borra los más viejos.
La carpeta `logs` no es una copia: es la misma carpeta que usa el programa, así
que lo que el programa borra también desaparece de ahí.

La base de datos, la configuración y los equipos no están en una carpeta de la
PC: quedan en el volumen `pac-data` de Docker.

Para correr los tests dentro de Docker:

```
docker build --target test .            backend (945 tests)
docker build --target frontend-test .   pantalla: tipos y 102 tests
```

En Windows conviene correrlos así y no con `dotnet test`: Smart App Control
puede bloquear los archivos recién compilados.

## Versiones fijadas

| Qué | Versión | Dónde está fijada |
|---|---|---|
| Node (compila la pantalla) | 22.23.5 | `Dockerfile`, `NODE_VERSION` |
| pnpm | 9.15.9 | `Dockerfile`, `PNPM_VERSION`; `frontend/package.json`, `packageManager` |
| SDK de .NET (compila el backend) | 10.0.404 | `Dockerfile`, `DOTNET_SDK_VERSION`; `backend/global.json` |
| ASP.NET (lo que queda en la imagen) | 10.0.15 | `Dockerfile`, `ASPNET_VERSION` |
| Sistema de la imagen final | Ubuntu 24.04 | viene con la imagen de ASP.NET |
| Paquetes de la pantalla | los de `frontend/pnpm-lock.yaml` | se instalan con `--frozen-lockfile` |
| Paquetes NuGet del backend | los de cada `packages.lock.json` | se restauran con `--locked-mode` |

Si un archivo de versiones no coincide con lo que pide el proyecto, la
construcción falla en vez de bajar otra versión.

Para agregar o actualizar un paquete NuGet: cambiar el `.csproj`, correr
`dotnet restore` en `backend\` y guardar los `packages.lock.json` que cambien.

## Puertos

| Puerto | Para qué | Abierto hacia |
|---|---|---|
| 5174/tcp | Pantalla y API | Solo esta PC (`127.0.0.1`) |
| 3000/udp | Aviso de los equipos | La red |
| 9980/tcp | Resultados de los equipos | La red |
| 631/tcp | Recepción por impresión | La red |

La consulta a equipos (OptiDist) no necesita publicar puertos: es el programa
el que llama al equipo, a su puerto 8825.

Los tres puertos de los equipos salen de la configuración (`limsUdpPort`,
`limsTcpPort`, `printPort`). Si se cambian ahí, hay que cambiar también las
líneas de `ports` en `docker-compose.yml`, porque Docker publica puertos fijos.

La API no tiene control de acceso. Por eso el puerto 5174 se publica solo en
`127.0.0.1`; no hay que cambiarlo a `0.0.0.0`.

## Dónde quedan los datos

- **Volumen `pac-data`, montado en `/data`:** la base de datos
  (`paccollector.db`: mensajes originales, muestras y catálogo de equipos), la
  configuración (`settings.json`), los plugins del usuario, los archivos de
  resultados (`db`, `recent`) y los registros (`logs`). Sobrevive a `docker compose down` y a reconstruir la
  imagen. Se borra solo con `docker compose down -v`.
- **Carpeta `export` de esta PC, montada en `/export`:** para las carpetas de
  exportación. En la pantalla hay que escribirlas como `/export/...`, no como
  `D:\...`: dentro del contenedor las rutas son de Linux. Se puede apuntar a
  otra carpeta de la PC con la variable `PAC_EXPORT_DIR`.

## Variables

| Variable | Valor en la imagen | Para qué |
|---|---|---|
| `PAC_COLLECTOR_DATA_DIR` | `/data` | Carpeta de datos |
| `PAC_COLLECTOR_HTTP_URL` | `http://0.0.0.0:5174` | Dónde escucha la API dentro del contenedor |
| `TZ` | `America/Argentina/Buenos_Aires` | Hora local, para "muestras de hoy" y los registros |

Fuera de Docker, sin esas variables, el programa sigue como antes: datos en
`C:\ProgramData\PacCollector` y API en `http://127.0.0.1:5174`.

## Límites en Docker Desktop (Windows)

Docker Desktop pone el contenedor detrás de una traducción de direcciones.
Eso tiene tres consecuencias para la recepción por red:

1. **Hay que elegir a mano la dirección que se anuncia a los equipos.** En
   Configuración, la dirección del servidor tiene que ser la de esta PC en la
   red del laboratorio. En "auto" el programa anunciaría la dirección interna
   del contenedor, a la que los equipos no llegan.
2. **El programa no ve la dirección real de cada equipo.** Todo lo que entra
   llega desde la dirección interna de Docker, sea del equipo que sea. El
   número de serie sí es el correcto, porque viene dentro del mensaje. Por eso:
   - la dirección de un equipo que envía figura **no disponible** en la
     pantalla (no se guarda la interna como si fuera la suya);
   - un aviso o una conexión no dicen de qué equipo vienen, así que un
     equipo que envía figura **sin señal** salvo en el minuto posterior a
     cada resultado;
   - el diagnóstico de red de Configuración avisa que no puede ver las
     placas de la PC.
   Los equipos por consulta (OptiDist) no tienen este problema: el programa
   los llama a su dirección y figuran en línea mientras contestan.
3. **Falta probarlo con un equipo real.** Un aviso por difusión mandado desde
   esta misma PC (por un adaptador de red interno) llega al contenedor y recibe
   la respuesta. No se probó un aviso que venga de otro aparato por el cable:
   ahí depende de que el firewall de Windows deje entrar el UDP 3000.

En un servidor Linux esos tres puntos desaparecen usando la red de la máquina:

```
docker compose -f docker-compose.yml -f docker-compose.linux-host.yml up --build -d
```

## Qué se probó

- La imagen se construye.
- El contenedor arranca, corre con un usuario sin privilegios y con la hora local.
- La pantalla y la API responden.
- Con el simulador (`pac-mock lims send`) desde la misma PC: aviso, respuesta,
  envío de una muestra, y la muestra queda guardada en `/data`.
- Cambio de puertos en caliente desde la API: la recepción se reinicia sola en
  los puertos nuevos.
- Un mensaje con el formato del OptiFuel (lista de resultados, símbolo de grado
  en la codificación de Windows) queda guardado como muestra.
- El mismo mensaje enviado dos veces se guarda una sola vez.
- Las muestras siguen estando después de reiniciar el contenedor.
- Las siete pantallas abren sin errores en el navegador y los avisos en vivo
  aparecen en el panel al llegar una muestra.
- La consulta a un OptiDist simulado: con la lectura de resultados apagada solo
  mira el estado; al encenderla, guarda la muestra.
- El alta de un equipo desde la pantalla del catálogo.
- Un mensaje con coma decimal, un valor que no es número y un punto de curva
  ilegible: queda guardado con el número bien leído, el texto original y avisos.
- Al detener el contenedor, la recepción espera a las conexiones en curso antes de cerrar.
- La hora de inicio de una muestra queda con la hora local del laboratorio (-03:00).
- Los cuatro informes de impresión de ejemplo, mandados por IPP con el simulador, quedan guardados como muestras.
- Los 945 tests del backend y los 102 de la pantalla pasan dentro de Docker.
- Con equipos reales del laboratorio, corriendo dentro de Docker: OptiFuel por red (27/11/2026), y OptiDist y OptiFlash por consulta (3/12/2026).
- Con el emulador de equipos (`emulador/1-encender-emulador.bat`): los 13 equipos emulados, por red, por consulta y por impresión.

No se probó: la variante para Linux.
