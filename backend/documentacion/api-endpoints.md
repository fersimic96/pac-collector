# API HTTP de PAC Collector

Estado al 27/11/2026. Todas las direcciones empiezan con `/api`. Las respuestas
son JSON con nombres en camelCase.

Cada punto de entrada recibe el pedido, llama a UN caso de uso de
`PacCollector.Application` y traduce el resultado a un código HTTP. Ningún punto
de entrada nombra una clase de Infraestructura; `Program.cs` es el único archivo
de la API que las conoce.

Cuando un pedido se rechaza, la respuesta trae `{ "errors": ["motivo", ...] }`.

## Salud

| Método | Dirección | Qué hace |
|---|---|---|
| GET | `/api/health` | Responde `{ "status": "ok" }` |

## Muestras

| Método | Dirección | Caso de uso | Qué hace |
|---|---|---|---|
| POST | `/api/samples/search` | `ListSamplesUseCase` | Busca con filtros y paginado |
| GET | `/api/samples/{uuid}` | `GetSampleUseCase` | Una muestra; 404 si no existe |
| POST | `/api/samples/retry-exports` | `RetryExportsUseCase` | Reintenta exportar las muestras guardadas cuyos archivos no se escribieron |
| POST | `/api/samples/reinterpret` | `ReinterpretSamplesUseCase` | Vuelve a interpretar todas las muestras guardadas desde sus mensajes originales, con los plugins de ahora. Para después de corregir cómo se lee un dato. Actualiza la muestra (misma uuid y fecha de recepción); si cambia de número de serie la pasa al equipo correcto. No reexporta ni borra muestras. Se puede repetir |

## Mensajes originales

Cada mensaje que llega de un equipo se guarda tal como llegó, antes de
interpretarlo.

| Método | Dirección | Caso de uso | Qué hace |
|---|---|---|---|
| GET | `/api/messages?limit=&status=` | `ListRawMessagesUseCase` | Últimos mensajes y qué pasó con cada uno |
| GET | `/api/messages/{id}/content` | `GetRawMessageContentUseCase` | El contenido original, byte por byte |
| GET | `/api/activity?after=&limit=` | `ListActivityUseCase` | Las últimas líneas del registro de actividad (conexiones, muestras, avisos y errores), para la pantalla Logs. `after`: el número de la última línea que la pantalla ya tiene. Cada línea: `id`, `at`, `level` (`info`, `ok`, `warn`, `error`), `text` y `detail` |

Estados: `received`, `processed`, `unknown`, `parse_failed`, `duplicate`,
`instrument_disabled`, `save_failed`.

## Equipos (catálogo)

| Método | Dirección | Caso de uso | Qué hace |
|---|---|---|---|
| GET | `/api/instruments` | `ListInstrumentsUseCase` | Lista el catálogo. `online` lo calcula el backend. `waitingForFolder` dice cuántas muestras del equipo esperan su carpeta destino |
| PUT | `/api/instruments/{serial}` | `SaveInstrumentUseCase` | Alta manual (201) o cambio de datos de catálogo (200) |
| PATCH | `/api/instruments/{serial}/alias` | `UpdateInstrumentAliasUseCase` | Cambia el alias |
| PATCH | `/api/instruments/{serial}/route` | `SetInstrumentRouteUseCase` | Cambia la ruta de exportación. Si el equipo queda con carpeta, bajan ahí, por detrás, las muestras que la esperaban |

En `PUT` y en `route`, un campo que no viene (o viene `null`) no se toca. En
`route`, un texto vacío borra ese campo.

Campos de `PUT`: `analyzerType`, `alias`, `enabled`, `connection`
(`lims_ethernet`, `print` o `poll`), `notes`, `ip` y, para la conexión por
consulta, `pollPort`, `pollIntervalMs`, `pollReadResults` y `pollAckResults`
(confirmarle al equipo cada resultado guardado; apagado de fábrica).

El alias de un equipo es uno solo y vive en el catálogo. Si se manda `alias` en
`route` para un equipo que está en el catálogo, se guarda ahí.

`route` contesta enseguida, sin esperar la bajada. Cuando la bajada termina
llega el aviso `folder_delivery_finished`. Explicado en
[muestras-esperando-carpeta.md](./muestras-esperando-carpeta.md).

Al guardar una carpeta, `route` revisa cómo está escrita:

| Qué pasa | Qué contesta |
|---|---|
| La carpeta está bien y existe | `204`, sin cuerpo |
| Se guardó, pero hay algo para revisar | `200` con `{ "warnings": ["..."] }` |
| No puede funcionar: no se guarda | `400` con `{ "errors": ["..."] }` |

No se guarda una carpeta escrita para otro sistema (una de Windows, como
`C:\lims\entrada`, cuando el programa corre en Docker o en Linux; una que empieza
con `/` cuando corre en Windows) ni una que no es una ruta completa (`LB_706`).
En Docker tampoco se guarda una carpeta que queda afuera de la compartida con la
PC (`/data/salida`, `/LB_706`): al guardarla bajan ahí las muestras que
esperaban, y quedarían adentro del contenedor, donde nadie las ve. El motivo
dice cómo hay que escribirla: en Docker, empezando con `/export/`.

La carpeta compartida es `/export`. Se puede cambiar con la variable
`PAC_COLLECTOR_EXPORT_DIR`.

Son avisos, y la carpeta se guarda igual:

- **No existía.** Puede ser un error de tipeo. Ejemplo: `/export/LB_70` en lugar
  de `/export/LB_706`.
- **Con ese nombre hay un archivo**, no una carpeta.

Para saber si existe, el programa solo mira: no crea la carpeta ni escribe
archivos de prueba.

## Configuración

| Método | Dirección | Caso de uso | Qué hace |
|---|---|---|---|
| GET | `/api/config` | `GetConfigUseCase` | La configuración completa |
| POST | `/api/config` | `UpdateConfigUseCase` | Valida, guarda y reinicia la recepción si cambió dirección, puertos o tiempos |

## Recepción

| Método | Dirección | Caso de uso | Qué hace |
|---|---|---|---|
| GET | `/api/server/status` | `GetServerStatusUseCase` | Estado, puertos abiertos, contadores y motivo si no pudo arrancar |
| POST | `/api/listeners/start` | `StartReceptionUseCase` | Arranca la recepción por red; 409 con el motivo si no pudo |
| POST | `/api/listeners/stop` | `StopReceptionUseCase` | La detiene |
| POST | `/api/print-listener/start` | `StartReceptionUseCase` | Arranca la recepción por impresión; 409 si no pudo |
| POST | `/api/print-listener/stop` | `StopReceptionUseCase` | La detiene |
| POST | `/api/poll-listener/start` | `StartReceptionUseCase` | Arranca la consulta a los equipos del catálogo con conexión por consulta |
| POST | `/api/poll-listener/stop` | `StopReceptionUseCase` | La detiene |

El estado incluye `pollRunning`, `pollError` y `pollDevices` (un registro por
equipo consultado: conectado, último error, si tiene un resultado pendiente).

## Plugins

| Método | Dirección | Caso de uso | Qué hace |
|---|---|---|---|
| GET | `/api/plugins` | `ListPluginsUseCase` | Plugins de red y por consulta |
| GET | `/api/instrument-types` | `ListInstrumentTypesUseCase` | Cómo se muestra cada tipo de equipo: resultado principal, etiqueta, unidad y campos |
| PATCH | `/api/plugins/{id}/enabled` | `SetPluginEnabledUseCase` | Habilita o deshabilita; 404 si no existe |
| POST | `/api/plugins/lims` | `UploadPluginUseCase` | Sube un plugin de red (el cuerpo es su especificación) |
| POST | `/api/plugins/print` | `UploadPluginUseCase` | Sube un plugin de impresión |
| DELETE | `/api/plugins/lims/{id}` | `DeletePluginUseCase` | Borra un plugin agregado por el usuario |
| DELETE | `/api/plugins/print/{id}` | `DeletePluginUseCase` | Ídem, de impresión |
| POST | `/api/plugins/reload` | `ReloadPluginsUseCase` | Vuelve a leer todos los plugins |

Códigos: 201/200 si se hizo, 400 si la especificación está mal, 404 si el plugin
no es uno agregado por el usuario, 500 si falló al guardar, borrar o recargar.
Las respuestas no incluyen rutas del disco.

## Máquina donde corre el programa

| Método | Dirección | Viene de | Qué hace |
|---|---|---|---|
| GET | `/api/network/local-ips` | `GetNetworkInfoUseCase` | Direcciones IPv4 |
| GET | `/api/network/interfaces` | `GetNetworkInfoUseCase` | Placas de red con máscara |
| GET | `/api/network/environment` | `GetNetworkInfoUseCase` | `{ "platform": …, "inContainer": true \| false }`. Dentro de un contenedor las placas de arriba son las del contenedor, no las de la PC |
| GET | `/api/system/platform` | contrato `IHostInfo` | `{ "platform": "windows" \| "linux" \| "macos" \| "unknown" }` |

## Avisos en vivo

`/api/events` es una conexión WebSocket. Cada aviso viaja como
`{ "type": "...", "data": { ... } }`.

Los nombres están fijados en `AppEventContract`
(`PacCollector.Application/Dtos/AppEventDto.cs`) y no dependen de las clases
internas. Los ejemplos de cada aviso están en
`frontend/src/domain/events/events.contract.json`; un test del backend y uno del
frontend leen ese mismo archivo.

Tipos: `beacon_received`, `instrument_discovered`, `sample_received`,
`sample_duplicate_skipped`, `sample_held`, `plugin_parse_failed`, `unknown_payload_received`,
`persistence_failed`.

## Nada viaja con clases internas

Todo lo que entra o sale por la API tiene una copia con forma propia en
`PacCollector.Application/Dtos/`. Las dos últimas que faltaban se hicieron el
30/11/2026:

- `GET/POST /api/config` usa `AppConfigDto` (`ConfigDtos.cs`). Antes viajaba
  `AppConfig`, la clase del dominio.
- `GET /api/plugins` usa `PluginOutputDto`. Antes viajaba la entidad `PluginInfo`.

Lo que viaja es igual que antes, letra por letra. `ConfigContractTests` avisa si
una clase de configuración gana o pierde un campo y su copia no lo acompaña.

## Seguridad

La API no tiene usuarios ni claves. Tiene dos protecciones:

- Escucha solo en `127.0.0.1`, y en Docker el puerto se publica solo en esa
  dirección. No hay que exponerla a la red.
- Rechaza con 403 los pedidos que un navegador manda desde otra página (los que
  traen un encabezado `Origin` distinto del propio sitio). No está habilitado
  CORS. Para desarrollar con el frontend en otro puerto, se agrega su origen en
  la variable `PAC_COLLECTOR_ALLOWED_ORIGINS`.
