# Muestras que esperan carpeta destino

Estado al 2/12/2026.

## Qué resuelve

Cada equipo puede tener una **carpeta destino**: la carpeta donde PAC Collector
deja un archivo por muestra, para que lo levante el LIMS. Se configura en la
pantalla Configuración, en "Salidas para automatización (hot folders)".

Un equipo puede empezar a mandar muestras **antes** de que alguien le cargue la
carpeta. Pasa, por ejemplo, el día que el programa se pone en marcha: todos los
equipos mandan a la vez mientras la persona todavía está configurando las
carpetas de a una.

Antes, esas muestras quedaban guardadas en la base, pero su archivo no aparecía
nunca en la carpeta: ni al cargarla, ni al reiniciar el programa.

Ahora funciona así:

1. Se conecta el equipo y llegan muestras. Quedan guardadas en la base.
2. Se configura el equipo y se elige su carpeta destino.
3. Apenas se guarda la carpeta, el programa baja ahí las muestras de ese equipo
   que la estaban esperando.
4. Desde ahí, cada muestra nueva va sola a la carpeta.

## Ejemplo

El OptiDist `15003` se conecta sin carpeta cargada y manda tres ensayos:
`D1`, `D2` y `D3`. Los tres quedan en la base, con la carpeta "en espera". En
Configuración, el equipo figura con "3 esperando carpeta".

Se le carga el formato "TXT LIMS clásico" y la carpeta `/export/LB_706`. En la
carpeta aparecen, en ese orden:

```
15003_D1_20261202_1010.txt
15003_D2_20261202_1050.txt
15003_D3_20261202_1130.txt
```

La pantalla dice "Bajaron 3 muestras a la carpeta." y en Logs queda:

```
[ok] Carpeta destino del equipo 15003: se bajaron 3 muestras que esperaban
```

El ensayo `D4`, que llega después, va directo a la carpeta.

## El estado de cada muestra

Cada muestra guarda en qué quedó su archivo de la carpeta destino. Es un dato
aparte del estado de exportación, que habla de los archivos propios del
programa.

| Estado | En la base (`samples.folder_state`) | Qué quiere decir |
|---|---|---|
| En espera | `waiting` | Todavía no bajó. El equipo no tenía carpeta cuando llegó, o todavía no se intentó |
| En carpeta | `written` | El archivo quedó escrito |
| Falló | `failed` | Se intentó y no se pudo. El motivo queda en `folder_error` |
| Sin estado | vacío | No lleva archivo en la carpeta, o es una muestra anterior a esta versión |

Una muestra recién guardada arranca "en espera". Así, si el programa se corta
entre guardar la muestra y escribir su archivo, al volver a arrancar la baja.

## Caso por caso

| Qué pasa | Qué hace el programa |
|---|---|
| Llega una muestra y el equipo no tiene carpeta | La guarda. Queda en espera |
| Llega una muestra y el equipo tiene carpeta | Escribe el archivo. Queda en carpeta |
| Se carga o se cambia la carpeta de un equipo | Baja las que esperan y las que fallaron de ese equipo, de la más vieja a la más nueva |
| Se carga solo el formato, sin la carpeta | Nada: todavía no hay a dónde bajar |
| La carpeta no se puede usar | La muestra queda en "falló", con el motivo. Las que siguen quedan en espera. No se insiste con todas |
| Se cambia la carpeta por otra | Las que ya bajaron no se mandan de nuevo |
| El equipo reenvía un ensayo con datos distintos mientras espera | Baja después, con los datos nuevos |
| El equipo reenvía un ensayo que ya bajó | No se manda de nuevo (igual que antes) |
| El formato elegido no genera archivo para esa muestra | Queda sin estado. Ejemplo: el texto clásico de LIMS es solo para ensayos de destilación |
| El programa se cierra en la mitad | Al arrancar sigue con las que quedaron |

**Varios equipos a la vez.** Cada equipo va por su lado, por número de serie.
Cargar la carpeta de uno baja solo las suyas. El orden en que se configuren no
importa.

**Cuándo se intenta.** Al guardar la salida de un equipo, al guardar la
configuración completa, al pedir que se reintenten las exportaciones
(`POST /api/samples/retry-exports`) y al arrancar el programa.

**No frena a nadie.** La bajada corre por detrás. Guardar la carpeta contesta
enseguida y la confirmación a los equipos no se demora.

## Lo que no cambia

La recepción, el guardado en la base, la confirmación al equipo, y el contenido
y el nombre de los archivos. Un archivo que baja después lleva el mismo nombre
que si hubiera bajado en el momento.

## A tener en cuenta

- **La base pasa a la versión 4.** Una vez abierta con esta versión del
  programa, una versión anterior ya no la abre. Antes de actualizar hay que
  respaldar la carpeta de datos.
- **Las muestras que ya estaban guardadas no bajan.** Al actualizar quedan sin
  estado: son ensayos anteriores. La excepción son las que nunca terminaron de
  exportarse, que quedan en espera.
- **Baja todo lo que esperaba, sin límite de fecha.** Si un equipo mandó su
  historial entero antes de tener carpeta, al cargarla baja el historial
  entero. La fecha de corte por equipo todavía no está hecha.
- **Si falla la carpeta, la exportación ya no figura como fallida.** Antes, una
  carpeta caída dejaba la muestra con la exportación fallida y sin la fila del
  `master.csv`. Ahora los archivos propios del programa quedan completos, y lo
  que queda marcado como fallido es el archivo de la carpeta.
- **El orden entre lo que baja y lo que llega.** Las que esperaban bajan en
  orden. Una muestra que llega justo mientras se están bajando va directo, y
  puede quedar escrita antes que alguna de las que esperaban.

## Dónde está en el código

| Capa | Archivo | Qué hace |
|---|---|---|
| Dominio | `Ports/ISampleRepository.cs` | `SampleFolderState` y los pedidos nuevos: marcar el estado, listar y contar las que esperan |
| Dominio | `Ports/IFileWriter.cs` | `WriteToFolderAsync` y su resultado, `FolderWriteResult` |
| Dominio | `Ports/DomainEvent.cs` | El aviso `FolderDeliveryFinished` |
| Aplicación | `Services/Pipeline/SampleExporter.cs` | Exportar son dos cosas: los archivos propios y el de la carpeta. Anota cada una |
| Aplicación | `UseCases/DeliverWaitingSamplesUseCase.cs` | Baja las que esperan de un equipo |
| Aplicación | `Services/FolderDeliveryQueue.cs` | Lo corre por detrás: un trabajo a la vez por equipo |
| Aplicación | `UseCases/ConfigUseCases.cs`, `RetryExportsUseCase.cs` | Piden la bajada |
| Aplicación | `UseCases/ListInstrumentsUseCase.cs` | `WaitingForFolder`, por equipo |
| Infraestructura | `Persistence/Sqlite/SqliteDatabase.cs` | Esquema versión 4 |
| Infraestructura | `Persistence/Sqlite/SqliteSampleRepository.cs` | Los pedidos nuevos |
| Infraestructura | `Filesystem/FileWriterImpl.cs`, `HotFolderExporter.cs` | El archivo de la carpeta, aparte de los propios |
| API | `Program.cs` | Registra las piezas y pide la bajada al arrancar |
| API | `ActivityLogging.cs` | La línea de la pantalla Logs |
| Pantalla | `adapters/ui/waitingForFolder.ts` | Los textos |
| Pantalla | `components/config/EquipmentRoutePanel.tsx`, `views/ConfigView.tsx` | Cuántas esperan y cómo terminó la bajada |

### Por la API

| Qué | Cómo |
|---|---|
| Cuántas esperan en cada equipo | `GET /api/instruments` → `waitingForFolder` |
| Cargar la carpeta | `PATCH /api/instruments/{serial}/route`. Contesta `204` enseguida; la bajada corre por detrás |
| Cuando termina | Aviso `folder_delivery_finished`, con `serial`, `written`, `failed`, `remaining` y `error` |

## Tests

| Archivo | Qué prueba |
|---|---|
| `tests/PacCollector.Api.Tests/WaitingForFolderTests.cs` | El caso completo por la API, con base y archivos reales |
| `tests/PacCollector.Infrastructure.Tests/FolderDeliveryTests.cs` | La bajada: orden, cada equipo por su lado, qué pasa si falla, que no se manda dos veces |
| `tests/PacCollector.Application.Tests/Services/FolderDeliveryQueueTests.cs` | La cola: uno a la vez por equipo, sin perder pedidos |
| `tests/PacCollector.Application.Tests/Services/PipelineStepsTests.cs` | El paso de exportar: las dos cosas, cada una con su estado |
| `tests/PacCollector.Infrastructure.Tests/Persistence/SqliteStoresTests.cs` | El estado en la base, y el paso de la versión 3 a la 4 |
| `tests/PacCollector.Infrastructure.Tests/Filesystem/FileWriterPipelineTests.cs` | El archivo de la carpeta: mismo nombre y contenido se escriba cuando se escriba |
| `frontend/src/adapters/ui/waitingForFolder.test.tsx` | Lo que dice la pantalla |
