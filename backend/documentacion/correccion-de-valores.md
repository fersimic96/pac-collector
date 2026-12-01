# Corrección de valores

Hay equipos cuyos valores no pueden ir al LIMS como salen. Cada analito lleva
una corrección que depende de **dos cosas**: el analito y el **punto de
muestreo** (el tanque o la línea de donde salió la muestra). El caso que lo
motivó es el OptiFuel.

Este mecanismo aplica esa corrección solo, antes de dejar el resultado
disponible para el LIMS, sin perder el valor original.

**Estado (30/11/2026): fases 1 y 2.** Está el motor, la base, la API y las
pantallas. **No hay reglas cargadas**: sin reglas el programa se comporta igual
que antes. Los factores reales salen del script del laboratorio.

En el código no se nombra a ningún equipo: las reglas se definen por tipo de
equipo.

---

## Las tres ideas que no se negocian

| Idea | Por qué |
|---|---|
| **El valor que mandó el equipo no se toca nunca.** El corregido se guarda aparte, con la regla que se usó | Trazabilidad. Y evita el error más peligroso: corregir dos veces un valor ya corregido. Todo cálculo parte del valor original |
| **Ante la duda, la muestra se retiene.** Se guarda y se le confirma al equipo, pero no se exporta | Mandar un valor sin corregir es justo lo que hay que evitar. Rechazarle la muestra al equipo no sirve: la reenviaría sin fin |
| **Un solo lugar decide qué valor sale** (`SampleExporter`) | Los formatos y las plantillas de exportación no saben que existe una corrección. No hay un camino que se pueda olvidar |

---

## Cómo queda una muestra

| Estado | Qué significa | ¿Se exporta? |
|---|---|---|
| Sin corrección | Su tipo de equipo no tiene reglas activas | Sí, como siempre |
| `corrected` | Se reconoció el punto de muestreo y se calcularon los valores | Sí, con los valores corregidos |
| `held` (retenida) | No se pudo corregir con seguridad | **No**, hasta que alguien la revise |
| `excluded` | No es un ensayo (el mensaje de prueba del equipo) | **No** |

Una muestra queda retenida cuando:

- no se reconoce el punto de muestreo en lo que escribió el operador;
- el texto coincide con más de un punto;
- un analito que lleva corrección trae un valor que no es un número;
- un analito no tiene regla para ese punto, y las reglas dicen retener.

---

## Las reglas

Un conjunto por tipo de equipo. **Los números de este ejemplo son inventados.**

```json
{
  "analyzerType": "OptiFuel",
  "enabled": true,
  "samplePoint": {
    "field": "sampleIdentifier",
    "points": [
      { "id": "PB11",  "names": ["PB11"] },
      { "id": "TK109", "names": ["TK109", "109"] },
      { "id": "TK112", "names": ["TK112", "112"] }
    ],
    "groups": { "TANQUES": ["TK109", "TK112"] }
  },
  "rules": [
    { "analyte": "RON", "points": ["PB11"],     "slope": 1.01, "intercept": 0,    "decimals": 1 },
    { "analyte": "RON", "points": ["@TANQUES"], "slope": 0.99, "intercept": 0,    "decimals": 1 },
    { "analyte": "MON", "points": ["@TANQUES"], "slope": 1.02, "intercept": -0.5 }
  ],
  "ignoreSampleIds": ["TestSampleID"],
  "whenAnalyteHasNoRule": "hold"
}
```

| Campo | Qué es |
|---|---|
| `enabled` | Con `false`, el programa se comporta como si no hubiera reglas |
| `samplePoint.field` | De qué dato de la muestra sale el punto de muestreo: `sampleIdentifier` o la clave de un dato adicional del mensaje (por ejemplo `LimsID`) |
| `points[].names` | Las formas aceptadas de escribir cada punto |
| `groups` | Puntos que comparten regla. En una regla se nombran con `@` |
| `rules[]` | corregido = valor × `slope` + `intercept`, con `decimals` decimales. Sin `decimals`, lleva los mismos que traía el valor del equipo |
| `ignoreSampleIds` | Identificadores que no son ensayos: no se corrigen ni se exportan |
| `whenAnalyteHasNoRule` | Qué hacer si el punto se reconoce pero un analito que lleva corrección no tiene regla para ese punto: `hold` (retener) o `passThrough` (dejarlo como llegó) |

El nombre del analito va **tal como llega del equipo**, con sus mayúsculas:
`RON`, `Benzene`, `C7 Aromatics`.

### Lo que se revisa al guardar

Las reglas con problemas no se guardan, y se dice cuál es cada problema:

- un analito que el tipo de equipo no tiene. Una regla con el analito mal
  escrito (`Ron`) no se aplicaría nunca, y ese valor saldría sin corregir sin
  que nadie lo note;
- el mismo nombre en dos puntos;
- dos reglas para el mismo analito y el mismo punto;
- un grupo o un punto que no existe;
- factor 0;
- un tipo de equipo sin plugin.

### Versiones

Cada guardado es una **versión nueva**. Las anteriores no se pisan: se puede
saber qué factor estaba vigente cada día. Una muestra ya corregida guarda con
qué versión se calculó, y **no cambia** cuando después cambia un factor.

---

## Cómo se reconoce el punto de muestreo

El operador lo escribe a mano en el equipo. En los ensayos reales hay `TK112`,
`tk 111 alc`, `TK 109ALC`, `112 alc`.

1. Mayúsculas y sin tildes.
2. El texto se parte en tramos: por espacios y signos, y en cada cambio entre
   letra y número. `tk 111 alc` → `TK`, `111`, `ALC`.
3. Se arman también los tramos vecinos pegados: `TK111`, `111ALC`, `TK111ALC`.
4. Un punto coincide si alguno de sus nombres es igual a un tramo o a una de
   esas combinaciones.

Tres cuidados para no reconocer un punto donde no lo hay:

| Cuidado | Ejemplo |
|---|---|
| No se pegan tramos separados por punto, coma, barra o dos puntos | `20.11` no es `2011`; `1.09` no es el tanque `109` |
| No se pegan dos números seguidos | `TK 1 12` no es `TK112` |
| Un nombre no empieza en el medio de una palabra | `PB111` no es el tanque `111`: es `PB11` con un dígito de más, y queda retenida |

Así `PB11`, `pb11`, `PB-11` y `PB 11` son el mismo punto, y un error de tipeo
(`PB1l`) no pasa en silencio.

**Nunca se adivina.** Si no coincide ninguno, o coinciden dos, la muestra se
retiene con el texto original a la vista.

---

## El cálculo

- **En decimal, no en punto flotante.** 1,1 × 1,1 da 1,21 y no
  1,2100000000000002.
- **Redondeo:** el 5 redondea hacia arriba (0,25 → 0,3).
- **Coma decimal:** `89,0` se lee como 89,0.
- **Valor vacío:** no hay nada que corregir.

---

## Qué sale en cada archivo

| Archivo | Qué valor lleva |
|---|---|
| Plantillas de la carpeta de salida al LIMS, CSV de la muestra, TXT de LIMS, CSV maestro, CSV de la curva | **Solo el corregido** |
| Informe legible (`.legible.txt`) | El corregido, y una sección **CORRECCIÓN** con el valor del equipo, la regla y el resultado. Es el único archivo de salida donde figura el valor original, y figura rotulado |
| Copia del mensaje original (`json` o `xml`) | El mensaje tal como llegó del equipo. **Trae los valores sin corregir**: es el registro de lo que mandó el equipo, no un archivo de resultados |

La copia del mensaje original es una decisión abierta: si el LIMS llegara a
leer esa carpeta, hay que dejar de escribirla para las muestras corregidas.

---

## Por dónde pasa en el código

| Capa | Dónde | Qué |
|---|---|---|
| Dominio | `PacCollector.Domain/Corrections/` | `CorrectionRuleSet` (las reglas y su validación), `SamplePointMatcher` (reconocer el punto), `CorrectionEngine` (el cálculo), `SampleCorrection` (lo que quedó en la muestra) |
| Dominio | `Entities/Sample.cs` | `Correction`, `IsHeldFromExport` y `ForReporting()`: la copia de la muestra con los valores corregidos |
| Dominio | `Ports/ICorrectionRuleStore.cs` | Contrato para leer y guardar reglas |
| Aplicación | `Services/Pipeline/CorrectionStep.cs` | El paso del camino de la muestra, entre "¿ya la tengo?" y "guardar" |
| Aplicación | `Services/Pipeline/SampleExporter.cs` | No exporta una retenida; exporta `ForReporting()` |
| Aplicación | `UseCases/CorrectionUseCases.cs` | Leer, guardar, vista previa y revisar una retenida |
| Infraestructura | `Persistence/Sqlite/SqliteCorrectionRuleStore.cs` | Las reglas en la base, con sus versiones |
| Infraestructura | `Persistence/Sqlite/SqliteDatabase.cs` | Esquema versión 3: tabla `correction_rule_sets` y columna `samples.correction_status` |
| API | `Endpoints/CorrectionEndpoints.cs` | Ver abajo |

## API

| Método | Dirección | Qué hace |
|---|---|---|
| GET | `/api/corrections` | Las reglas vigentes de todos los tipos de equipo |
| GET | `/api/corrections/{tipo}` | Las de un tipo; 404 si no tiene |
| GET | `/api/corrections/{tipo}/history` | Todas las versiones, de la más nueva a la más vieja |
| PUT | `/api/corrections/{tipo}` | Guarda una versión nueva. Con problemas: 400 y la lista |
| POST | `/api/corrections/{tipo}/preview` | Qué harían unas reglas, **sin guardarlas**, con las últimas muestras de ese tipo |
| POST | `/api/samples/{uuid}/sample-point` | Asigna el punto de muestreo a una retenida (`{ "pointId": "PB11" }`). Sin `pointId`, la vuelve a pasar por las reglas de ahora. Si queda corregida, se exporta |
| POST | `/api/samples/search` | Filtro nuevo: `correctionStatus` = `held`, `corrected` o `excluded` |

Solo se puede revisar una muestra **retenida**. Una ya corregida ya se informó:
cambiarle el punto mandaría al LIMS un segundo valor para el mismo ensayo.

Cada muestra trae `correction` (o `null`). Los valores de `extra` son siempre
los que mandó el equipo.

Aviso en vivo nuevo: `sample_held`.

---

## Las pantallas

| Pantalla | Qué tiene |
|---|---|
| **Correcciones** (`CorrectionsView.tsx`) | El editor: por tipo de equipo, los puntos de muestreo, la grilla de factores (analito × punto), la vista previa y el historial de versiones |
| **Muestras** | En la lista, la marca Corregida / Retenida / No es un ensayo y el filtro por corrección. En el detalle, el valor del equipo, la cuenta y el corregido; y para una retenida, asignar el punto de muestreo |
| **Dashboard** | Un aviso cuando hay muestras retenidas |
| **Análisis** | Compara los valores que se informan (los corregidos, si los hay) |

Por dónde pasa en el frontend:

| Capa | Dónde | Qué |
|---|---|---|
| Dominio | `domain/outputDTO/CorrectionOutputDTO.ts` | Lo que entrega y recibe el backend |
| Dominio | `domain/entities/Correction.ts` | `reported()`: la muestra con los valores corregidos, para mostrar |
| Dominio | `domain/entities/CorrectionGrid.ts` | La grilla del editor: pasa de reglas a casillas y de casillas a reglas |
| Aplicación | `application/ports/ICorrectionRepository.ts` | El contrato |
| Infraestructura | `infrastructure/repositories/CorrectionRepositoryImpl.ts` | Los pedidos al backend |
| Presentación | `presentation/views/CorrectionsView.tsx` y `components/corrections/` | La pantalla y sus tarjetas |
| Presentación | `components/samples/CorrectionSection.tsx` | La corrección en el detalle de una muestra |

Dos cosas del editor que conviene saber:

- **Trabaja con casillas, no con grupos.** Al abrir unas reglas que usan grupos
  (`@TANQUES`), cada punto del grupo queda con su casilla. Al guardar desde la
  pantalla, las casillas iguales de una fila salen como una sola regla con su
  lista de puntos, sin grupos. El resultado es el mismo.
- **Los decimales se editan por fila.** Si unas reglas cargadas por la API traen
  decimales distintos según el punto para un mismo analito, la fila toma los de
  la primera.

## Antes de activar reglas reales

1. Cargar los puntos y los factores con la corrección **apagada**, y guardar.
2. Usar la **vista previa**, que muestra qué pasaría con las muestras ya
   guardadas, y comparar valor por valor contra la salida del script del
   laboratorio.
3. Recién entonces encender la corrección y guardar.

## Tests

| Archivo | Qué prueba |
|---|---|
| `tests/PacCollector.Domain.Tests/Corrections/CorrectionTests.cs` | El punto de muestreo con los textos reales, el cálculo, cuándo se retiene, la validación de las reglas |
| `tests/PacCollector.Application.Tests/Services/CorrectionStepTests.cs` | El paso solo |
| `tests/PacCollector.Infrastructure.Tests/CorrectionPipelineTests.cs` | El mensaje real del OptiFuel de punta a punta, con la base de verdad: corregida, retenida, liberar, mensaje de prueba, que ningún formato lleve el valor original, historial de reglas |
| `tests/PacCollector.Api.Tests/CorrectionEndpointTests.cs` | Lo mismo por la API |
| `frontend/src/domain/entities/CorrectionGrid.test.ts` | La grilla del editor y la muestra "como se informa" |
| `frontend/src/adapters/ui/correctionScreens.test.tsx` | Las pantallas: la marca en la lista, el detalle de una retenida, asignar el punto, guardar y la vista previa |
