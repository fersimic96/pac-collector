# Application — Services

Path: `src/PacCollector.Application/Services/`

Acá está **el camino de la muestra**: lo que le pasa a cada mensaje que llega
de un equipo, desde que entra hasta que queda guardado y exportado. Es el
corazón del programa.

Desde el 30/11/2026 está partido en dos niveles:

- `SampleProcessingService.cs` — **la receta**: en qué orden se hacen las
  cosas y qué pasa si una falla. No hace el trabajo de ningún paso.
- `Pipeline\` — **los pasos**, uno por archivo. Cada uno se puede leer y
  probar por separado.

Antes todo estaba en una sola clase de 569 líneas.

---

## El orden, siempre el mismo

| N.º | Qué | Pieza |
|---|---|---|
| 1 | Guardar el mensaje original tal como llegó. Desde acá no se pierde | `RawMessageJournal` |
| 2 | Buscar quién lo sabe interpretar (el plugin) | `MessageInterpretation` |
| 3 | Interpretarlo: sale una muestra. Se revisa que sea coherente y se la termina de armar | `MessageInterpretation`, `Sample.Validate()`, `SampleFinisher` |
| 4 | Anotar el equipo en el catálogo. Si está deshabilitado, cortar | `InstrumentCatalogStep` |
| 5 | Ver si la muestra ya estaba guardada | `DuplicateCheck` |
| 5b | Corregir los valores, si el tipo de equipo tiene reglas activas | `CorrectionStep` |
| 6 | Guardar la muestra. Recién acá se le confirma al equipo | `ISampleRepository` |
| 7 | Escribir los archivos de exportación. Una muestra retenida por la corrección no se escribe | `SampleExporter` |
| 8 | Avisar a la pantalla | `IEventBus` |

### Qué se le responde al equipo

Lo decide quien llama, según cómo termina `SampleProcessingService`:

- **Devuelve `true` o `false` sin error:** "recibido". El mensaje está guardado.
- **Lanza una excepción:** "rechazado". No se pudo guardar el mensaje, el
  plugin no lo pudo interpretar, o no se pudo guardar la muestra.

Si falla el paso 7 la muestra ya está guardada: se anota que la exportación
quedó pendiente y se reintenta después. No se rechaza al equipo por eso.

### Cómo termina cada caso

| Qué pasa | Estado del mensaje original | Devuelve |
|---|---|---|
| Se guardó la muestra | `processed` | `true` |
| No hay plugin para ese mensaje, o no dice de qué equipo es | `unknown` | `false` |
| El plugin no pudo interpretarlo, o la muestra no es válida | `parse_failed` | lanza el error |
| El equipo está deshabilitado en el catálogo | `instrument_disabled` | `false` |
| La muestra ya estaba | `duplicate` | `false` |
| La muestra ya estaba, incompleta, y esta la completa | `processed` | `true` |
| La muestra ya estaba, y el equipo la reenvió con datos distintos | `processed` | `true` |
| No se pudo guardar la muestra | `save_failed` | lanza el error |
| No se pudo guardar ni el mensaje original | (no queda) | lanza `MessageNotStoredException` |

---

## SampleProcessingService.cs — la receta

**Constructor.** Recibe los contratos de `Domain.Ports` y arma los pasos:

```csharp
public SampleProcessingService(
    IPluginRegistry plugins,
    ISampleRepository samples,
    IInstrumentRepository instruments,
    IRawMessageStore rawMessages,
    IFileWriter files,
    IEventBus events,
    TimeProvider time,
    IHostInfo? host = null,
    ICorrectionRuleStore? corrections = null)
```

**Entradas**, una por camino de llegada:

| Método | Para qué |
|---|---|
| `ProcessRawMessageAsync(raw, sourceIp)` | Un mensaje que el equipo mandó por red |
| `ProcessPrintMessageAsync(raw, sourceIp)` | Un informe que el equipo mandó a imprimir |
| `ProcessPollResultAsync(raw, analyzerType, sourceIp)` | Un resultado pedido a un equipo. El tipo no viene en el mensaje: lo sabe el conector |
| `ExportAsync(sample)` | Reintentar la exportación de una muestra guardada |
| `ReinterpretAsync(message)` | Volver a interpretar una muestra guardada |
| `ReviewHeldAsync(sample, punto)` | Volver a pasar por la corrección una muestra retenida, con el punto de muestreo elegido a mano. Si queda corregida, se exporta |

Las tres primeras llaman al mismo `ProcessAsync`, que recorre los ocho pasos.

---

## Pipeline — los pasos

### RawMessageJournal — la bitácora del mensaje

Guarda el mensaje antes que nada (paso 1) y después anota en ese mismo
registro en qué terminó: `UnknownAsync`, `ParseFailedAsync`,
`InstrumentDisabledAsync`, `DuplicateAsync`, `SaveFailedAsync`,
`ProcessedAsync`. De un mensaje no reconocido deja además una copia en archivo;
si esa copia falla, el mensaje sigue guardado en la base.

### MessageInterpretation — pasos 2 y 3

Busca el plugin y le pide que interprete. No guarda ni anota nada: devuelve
una `Interpretation`, que es una de tres cosas.

| Resultado | Cuándo |
|---|---|
| `Sample` | Se interpretó |
| `UnknownReason` | No hay quién lo interprete |
| `Failure` | Había plugin, pero no pudo |

Cómo elige el plugin según el camino:

| Camino | Cómo sabe qué plugin usar |
|---|---|
| Red | Por el campo `AnalyzerType` del mensaje |
| Consulta | Por el tipo que le pasa el conector |
| Impresión | Le pregunta a cada plugin de impresión si el informe es suyo, y usa el primero que lo puede leer |

Lo usan el camino normal y `SampleReinterpreter`.

### SampleFinisher — terminar de armar la muestra

Le pone la huella del mensaje, le inventa un identificador si el equipo no
mandó ninguno (siempre el mismo para el mismo mensaje) y le agrega los avisos
de lo que le falta, por ejemplo una destilación sin curva.

### InstrumentCatalogStep — paso 4

Anota que el equipo dio señales de vida. Si es la primera vez que se lo ve, lo
da de alta con la forma en que llegó (red, impresión o consulta). Devuelve si
está habilitado. La dirección interna compartida de Docker Desktop no se anota
como la del equipo.

### DuplicateCheck — paso 5

Una muestra es repetida si ya hay una del mismo equipo nacida de un mensaje
idéntico, o del mismo ensayo (mismo identificador y misma hora de inicio).
Devuelve un `StoredRun`:

| Campo | Qué significa |
|---|---|
| `Duplicate` | Ya está guardada y no hay nada que hacer |
| `Incomplete` | Ya está guardada, pero sin curva, y la que llega la trae: se completa esa misma muestra |
| `Changed` | Ya está guardada, y el equipo la volvió a mandar con algún dato distinto: se actualiza esa misma muestra y **no se vuelve a exportar** (igual que IRIS). Queda un aviso en la muestra y en el registro |

`Changed` solo vale si el reenvío llega por el mismo camino que el original
(red, impresión o consulta): el informe impreso de un ensayo que ya se leyó por
consulta trae menos datos, y no es un cambio. Y nunca se cambia una muestra
completa por una versión sin curva. La comparación está en `SampleComparison`.

### CorrectionStep — paso 5b

Si el tipo de equipo tiene reglas de corrección activas, busca el punto de
muestreo, calcula los valores corregidos y los deja anotados en la muestra
(`Sample.Correction`). Los valores que mandó el equipo no se tocan. Si no puede
corregir con seguridad, la muestra queda **retenida**: se guarda y se le
confirma al equipo, pero no se exporta.

Sin reglas, o con las reglas apagadas, la muestra sale de este paso igual que
entró. El cálculo no está acá: está en `Domain/Corrections`. Todo el mecanismo
está explicado en [correccion-de-valores.md](./correccion-de-valores.md).

`Carry` es para una muestra guardada que se vuelve a armar desde su mensaje
(reinterpretar, o completar un ensayo): conserva la corrección que tenía, y
solo la recalcula si cambió un valor de origen.

### SampleExporter — paso 7

**Es el único lugar que decide qué valor sale.** A quien escribe los archivos
le pasa `sample.ForReporting()`: la copia de la muestra con los valores
corregidos, si los tiene. Una muestra retenida no se escribe.

Escribe los archivos de una muestra ya guardada y anota cómo terminó
(`exported` o `failed`). No lanza excepciones. Tiene además `TryAsync`, que
usan los pasos posteriores al guardado: si uno falla se avisa, pero el camino
sigue.

### SampleReinterpreter — volver a interpretar

No es parte del camino normal. Toma el mensaje original de una muestra ya
guardada, lo interpreta con los plugins de ahora y actualiza la muestra si algo
cambió. Conserva su identidad y su fecha de recepción. No vuelve a exportar ni
borra nada. Lo usa `ReinterpretSamplesUseCase` (`POST /api/samples/reinterpret`).

---

## Cómo agregar un paso nuevo

Por ejemplo, corregir un valor antes de guardar la muestra.

1. Escribir una clase en `Pipeline\` que haga solo eso, con sus tests.
2. Crearla en el constructor de `SampleProcessingService`.
3. Llamarla desde `ProcessAsync`, en el lugar del orden que le toca.

Los demás pasos no se tocan.

Si el paso cambia la muestra, hay que decidir si también corre en
`SampleReinterpreter`: si no, una muestra vuelta a interpretar quedaría sin
ese cambio.

---

## Tests

| Archivo | Qué prueba |
|---|---|
| `tests/PacCollector.Application.Tests/Services/SampleProcessingServiceTests.cs` | El camino completo, con cada final posible |
| `tests/PacCollector.Application.Tests/Services/PipelineStepsTests.cs` | Cada paso por separado |
| `tests/PacCollector.Application.Tests/Services/CorrectionStepTests.cs` | El paso de corrección |
| `tests/PacCollector.Infrastructure.Tests/CorrectionPipelineTests.cs` | La corrección de punta a punta, con el mensaje real del OptiFuel |
| `tests/PacCollector.Infrastructure.Tests/LabSessionFixesTests.cs` | El camino con plugins y base reales, y la reinterpretación |
