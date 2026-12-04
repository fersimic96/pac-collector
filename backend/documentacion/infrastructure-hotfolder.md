# Infrastructure — Hotfolder

Path: `src/PacCollector.Infrastructure/Hotfolder/`

Motor de templates JSON para producir el archivo del hotfolder que el LIMS
de YPF levanta. Es el output que conecta el colector con el resto del
ecosistema de información del laboratorio.

---

## HotfolderTemplate.cs
Path: `src/PacCollector.Infrastructure/Hotfolder/HotfolderTemplate.cs`

Schema declarativo de un template de output. Permite definir formatos
nuevos drop-eando un `.json` en `DataDir/hotfolder-templates/`.

### Propiedades

| Propiedad | Tipo | Para qué |
|---|---|---|
| `Name` | `string` | Nombre único. Por este nombre se lo referencia desde InstrumentRoute. |
| `FilenameTemplate` | `string` | Template del nombre del archivo (acepta tokens). |
| `Encoding` | `string` | Con qué codificación se escribe: `"utf-8"` (por default, sin marca al principio), `"utf-8-bom"` o `"windows-1252"` (la de IRIS: una `ñ` es un byte). Otro valor hace que la plantilla se rechace al cargar. |
| `KeepSpacesInFilename` | `bool` | Si true, el nombre del archivo conserva los espacios (`Tk 110.txt`, como IRIS). Por default pasan a `_` (`Tk_110.txt`). |
| `LineEnding` | `string` | `"LF"` o `"CRLF"`. |
| `TrimEmptyLines` | `bool` | Si true, líneas vacías resultantes no emiten EOL. |
| `ValueEscaping` | `string` | Cómo se protege cada valor del equipo: `"csv"` (entre comillas si trae el separador, comillas o un salto de línea), `"line"` (los saltos de línea pasan a ser un espacio; es el valor por defecto) o `"none"`. No toca el texto fijo de la plantilla. |
| `CsvDelimiter` | `string` | El separador de columnas cuando `ValueEscaping` es `"csv"`. Un solo carácter; `";"` por defecto. |
| `LimsDefaultFor` | `List<string>` | Tipos de equipo para los que esta plantilla ES el archivo de texto de LIMS. Si un equipo de ese tipo tiene elegido el formato "LIMS", se escribe con esta plantilla en lugar del texto clásico. Ej: `["OptiDist"]`. Vacío: solo se usa si la ruta del equipo la nombra. |
| `OnlyIf` | `string?` | Condición para servir a una muestra: un texto con tokens que tiene que dar algo. Ej: `"{Extra.CommonResultData.chSerialNumber}"` solo da texto en las muestras que el OptiDist entregó por consulta. |
| `Lines` | `List<string>` | Las líneas del archivo. Cada una puede tener tokens. |

### Sintaxis de los templates

#### Tokens básicos
`{Path}` → valor del campo. Ej: `{Serial}` → `"1216"`.

`{Path:format}` → con format .NET. Ej: `{Ibp:F2}` → `"50.50"`.

`{Path|Fallback}` → fallback chain. Ej: `{Alias|AnalyzerType}` → usa Alias
si no es null, si no AnalyzerType.

`{Path|Fallback|Literal}` → último segmento sin resolver se trata como
literal. Ej: `{StartAt:yyyy-MM-dd|NaN}` → `"NaN"` si StartAt es null.

#### Paths conocidos

| Path | Devuelve |
|---|---|
| `Serial` | Serial del equipo. |
| `AnalyzerType` | Tipo. |
| `SampleIdentifier` | ID de la muestra. |
| `Operator` | Operador (null si no hay). |
| `Program` | Programa/norma. |
| `Alias` | Alias configurado (null si no hay). |
| `Ibp`, `Fbp`, `Residue`, `Recovery`, `FbpVolume` | Doubles, null si no hay. |
| `EndOfTest` | `"true"` o `"false"` o null. |
| `StartAt`, `EndAt`, `ReceivedAt` | Fechas. |
| `SourceIp` | IP. |
| `Extra.XXX` | Campo del Extra dictionary por key. |

#### Línea condicional
`?{Path}?contenido` → la línea se emite SOLO si `{Path}` resuelve a no-null
y no-empty. Si null → se skipea la línea entera.

Ej: `?{Operator}?Operator;{Operator}` — solo emite la línea si hay
operator.

#### ForEach
`{Curve.ForEach: <row-template>}` → expande a N líneas, una por punto de la
curva. Dentro del row-template hay variables especiales:
- `{PctRecovered}` — porcentaje (5, 10, 50, 95.5, etc.).
- `{PctLabel}` — formato `"5%"` o `"12.5%"`.
- `{PctPadded4}` — `"0005"`, `"0095"` (zero-padded a 4).
- `{TemperatureC}` — temperatura.

`{Extra.ForEach: <row-template>}` → expande por cada entrada del Extra
dict. Variables especiales:
- `{Key}` — la clave.
- `{Value}` — el valor.

> El campo `hpgl_curve` (bloque binario) se EXCLUYE automáticamente del
> Extra.ForEach.

#### Valores del equipo divididos
El equipo manda muchos valores como enteros: `96600` son 96,6 %. Un formato
que termina en `/divisor` divide antes de escribir:

| Token | El equipo mandó | Se escribe |
|---|---|---|
| `{Extra.CommonResultData.lRecovery:F1/1000\|NaN}` | `96600` | `96.6` |
| `{Extra.CommonResultData.lAirPressureAtStart:F1/1000\|NaN}` | `89619` (Pa) | `89.6` (kPa) |
| `{Extra.Standard.nDistIBPMin:F0/60\|NaN}` | `300` (segundos) | `5` (minutos) |
| `{Extra.CommonResultData.lRecovery:F1/1000\|NaN}` | `-2147483648` (sin dato) | `NaN` |

- Si el equipo marcó "sin dato" (`-2147483648`, `2147483648`, `-32768`,
  `32768`) el token no resuelve y se usa el reemplazo.
- La cuenta se hace en decimal para redondear como IRIS: `34450` → `34.5`.
- Nunca se escribe `-0.0`.
- Un `Extra` SIN formato se escribe tal como llegó, igual que antes.

#### Listas de valores del equipo (`Array`)
Son las etiquetas del resultado del OptiDist que terminan en `_bin`: las
curvas y los resultados de las especificaciones. No están en `Extra` ni se
guardan con la muestra: se leen del mensaje original (`SampleArrays.Of`), así
que también están para las muestras recibidas antes.

- `{Array.<lista>[n]:formato}` — la posición `n`.
  Ej: `{Array.DistData.alVapTempCorrected_bin[5]:F1/1000|NaN}` es la
  temperatura corregida al 5 % recuperado.
- `{Array.ForEach.<lista>:<row-template>}` — una línea por cada valor con
  dato. Adentro están `{Value}` (con formato) e `{Index}`. Si no hay ningún
  valor no escribe NINGUNA línea (ni una vacía).

| Lista | Qué es | Divisor |
|---|---|---|
| `DistData.alVapTempCorrected_bin` | temperatura corregida por presión, posición = % recuperado | 1000 |
| `DistData.alVapTempEvaporated_bin` | temperatura, posición = % evaporado | 1000 |
| `DistData.anHeatTemp_bin` | temperatura del calentador | 10 |
| `DistData.anDistRate_bin` | caudal de destilación (ml/min) | 10 |
| `SpecPointResults.alResultTempSpeclimitBarom_bin` | % recuperado en cada temperatura de especificación del producto | 1000 |
| `SpecPointResults.alResultTempSpeclimitEvap_bin` | % evaporado en cada temperatura de especificación del producto | 1000 |

---

## HotfolderTemplateLoader.cs
Path: `src/PacCollector.Infrastructure/Hotfolder/HotfolderTemplateLoader.cs`

Carga templates desde dos fuentes:
1. **Embedded resources** del assembly
   (`PacCollector.Infrastructure.Hotfolder.Templates.*.json`).
2. **Override en disco**: `DataDir/hotfolder-templates/*.json`.

Override pisa por Name. Override es **tolerante** a JSON malo (skip +
warning), embedded es strict.

### `LoadAll(overrideDir?) → IReadOnlyList<HotfolderTemplate>` (static)

### `LoadFromFile(path) → HotfolderTemplate` (static)
Carga un archivo específico (strict).

### Validación (`ValidateOrThrow`)
Tira `ConfigInvalidException` si:
- `name` vacío.
- `filenameTemplate` vacío.
- `lines` array vacío.
- `lineEnding` no es ni `"LF"` ni `"CRLF"`.
- `valueEscaping` no es `"csv"`, `"line"` ni `"none"`.
- `valueEscaping` es `"csv"` y `csvDelimiter` no es un solo carácter.

### Valores protegidos

El operador, el identificador de la muestra o el programa los escribe una
persona en el equipo, y pueden traer una coma, un punto y coma, comillas o un
salto de línea. Cada valor pasa por `Filesystem\FieldGuard.cs` antes de
escribirse, en las plantillas y en los formatos escritos en código:

| Archivo | Cómo se protege |
|---|---|
| `master.csv` | Entre comillas si trae coma, comillas o salto de línea. Un texto que empieza con `=`, `+`, `-` o `@` lleva un apóstrofo adelante, para que una planilla de cálculo no lo tome como fórmula |
| CSV de todos los datos (`;`) y curva en CSV (`,`) | Entre comillas si trae el separador, comillas o salto de línea |
| TXT estilo LIMS Ethernet e informe legible | Los saltos de línea pasan a ser un espacio |
| TXT clásico de LIMS (`CLAVE;VALOR;`) | No admite comillas: el separador y los saltos de línea dentro del valor pasan a ser un espacio |

---

## HotfolderTemplateRenderer.cs
Path: `src/PacCollector.Infrastructure/Hotfolder/HotfolderTemplateRenderer.cs`

El **motor de render**. Toma un template + sample + alias, devuelve filename
+ body.

### `RenderResult` (record)
`record RenderResult(string Filename, string Body)`.

### `Render(template, sample, alias) → RenderResult` (static)

1. Crea `RenderContext(sample, alias)`.
2. Renderea el `FilenameTemplate` con substitución de tokens.
3. Determina el EOL (`\n` o `\r\n`) según `LineEnding`.
4. Itera cada línea del template:
   - Llama `RenderLine(line, ctx, eol)`.
   - Si devuelve null → skip (condicional fallida).
   - Si devuelve string vacío y `TrimEmptyLines` → skip.
   - Else → append + eol (si no termina ya en eol).
5. Devuelve filename + body concatenado.

### `RenderLine(line, ctx, eol) → string?` (private)

1. Si la línea empieza con `?`:
   - Busca el `?` de cierre.
   - Evalúa la expresión entre `?...?` con `SubstituteTokens`.
   - Si vacía → return null (skip).
   - Si no → consume el prefijo, sigue con el resto de la línea.
2. Si la línea matchea `{Curve.ForEach: ...}` o `{Extra.ForEach: ...}` →
   `TryExpandForEach` y devuelve la expansión.
3. Si no → `SubstituteTokens(line, ctx)`.

### `SubstituteTokens(template, ctx) → string` (private)

Itera el template buscando `{...}`. Para cada match:
- Extrae la expresión interna.
- Resuelve con `ResolveExpression`.
- Append el resultado.

### `ResolveExpression(expr, ctx) → string?` (private)

Splittea por `|` para fallbacks. Para cada parte:
- Splittea por `:` para extraer format.
- Llama `ResolvePath(path, format, ctx)`.
- Si devuelve no-null → es el resultado.
- Si todos fallan Y hay >1 segmento → el último se trata como literal.
- Si hay 1 solo segmento sin resolver → null (no devolver el path name como
  literal accidental).

### `ResolvePath(path, format, ctx) → string?` (private)

- Si empieza con `Extra.` → lookup en `sample.Extra`.
- Si hay CurvePoint en contexto y path matchea `PctRecovered` /
  `PctLabel` / `PctPadded4` / `TemperatureC` → devuelve ese.
- Si hay ExtraEntry en contexto y path matchea `Key` / `Value` → devuelve
  ese.
- Si no, switch sobre paths conocidos del Sample.

### `TryExpandForEach(line, ctx, eol) → string?` (private)
Reconoce `{Curve.ForEach: <row>}` o `{Extra.ForEach: <row>}`:
- Itera la colección.
- Para cada item crea un sub-context con esa entrada.
- Renderea el row template con ese context.
- Junta con eol.

### RenderContext (private class)
Lleva el `Sample`, el `alias?`, y opcionalmente el `CurvePoint` o
`(string, string)` de Extra entry actual.

Métodos:
- `WithCurvePoint(p)` — devuelve nuevo context con el point.
- `WithExtraEntry(k, v)` — devuelve nuevo context con la entry.

---

## Templates embedded

Los 4 templates built-in viven en
`src/PacCollector.Infrastructure/Hotfolder/Templates/`:

### lims-ethernet-txt.json
Replica el formato del LimsEthernet enum. Multilínea con etiquetas en
inglés (`Status: C`, `Instrument`, `Sample`, etc.). EOL: CRLF.

### optidist-iris-txt.json
El archivo de LIMS del OptiDist, igual al que escribía IRIS con la plantilla
del laboratorio (`LB_701_DEST_OPTIDIST`): 146 líneas fijas (encabezado,
`PRODUCT`, `STANDARD`, `Corrected`, `Evaporated`, `Heating`, `Rate`) y después
`Barom. Correction:` con la curva corregida completa, un valor por línea, y
tres líneas vacías. EOL: CRLF.

- **Nombre del archivo:** `{SampleIdentifier|Serial}.txt`, con los espacios
  conservados. Es el nombre de la muestra, igual que en IRIS (`1009602.txt`,
  `Tk 110-20260512.txt`). Si la muestra no trae nombre, se usa el número de
  serie del equipo. Si ya hay un archivo con ese nombre y otro contenido (se
  repitió el ensayo de la misma muestra) no se pisa: el segundo queda
  `1035933_2.txt`. Las opciones "Naming de archivos" de la pantalla
  Configuración no se aplican a este archivo.
- **Codificación:** `windows-1252`, la que usa IRIS. Con letras sin acento da
  los mismos bytes que UTF-8.
- Declara `limsDefaultFor: ["OptiDist"]`: es lo que se escribe cuando un
  OptiDist tiene elegido el formato "LIMS". No hace falta nombrarla en la ruta.
- Declara `onlyIf: "{Extra.CommonResultData.chSerialNumber}"`: solo sirve para
  las muestras que el equipo entregó por consulta. El informe impreso del
  OptiDist no trae esos datos y sigue con el texto clásico.
- Seis líneas llevan `NaN` fijo porque así están en los 49 archivos reales de
  IRIS que se usaron de referencia: `Condenser temp. delta`, `FBP detection at`,
  `Final power adjustment at`, `Dry point delay`, `Min. distillation rate` y
  `Max. distillation rate`.
- Las etiquetas `RECUPERADO A 250 C`, `RECUPERADO A 350 C`, `EVAPORADO A 70 C`,
  `EVAPORADO A 100 C` y `EVAPORADO A 150 C` son texto fijo de la plantilla del
  laboratorio. El valor es el de la fila 0, 1 o 2 de las especificaciones de
  temperatura del producto.

Los tests `OptiDistIrisTemplateTests` comparan cada línea fija con
`Fixtures/optidist-iris-forma.txt`: la etiqueta exacta y el tipo de valor que
tiene esa línea en los archivos reales de IRIS.

### csv-all.json
Replica el formato CsvAll. Pares `Key;Value`. Lineas condicionales para los
campos opcionales. EOL: CRLF.

### curve-csv.json
Replica el formato Csv (solo curva). Header `AnalyzerSN`, `SampleID`,
`%Recuperado,Temperatura (°C)`. EOL: LF.

---

## Cómo se conecta con el resto

`FileWriterImpl.WriteHotFolderAsync` lee `InstrumentRoute.HotFolderTemplate`
(o `InstrumentSettings.HotFolderTemplate`):
- Si está seteado y el template existe en `_templates` → renderea con el
  engine y escribe.
- Si no, y el formato elegido es "LIMS" (`LimsEthernet`): busca una plantilla
  que declare el tipo de equipo de la muestra en `LimsDefaultFor` y cuya
  condición `OnlyIf` se cumpla. Si la hay, la plantilla pone el contenido, el
  nombre del archivo y la codificación.
- Si no → fallback al enum `HotFolderFormat` con los métodos de format
  hardcoded.

### El nombre y los bytes del archivo
- Cada valor del equipo que entra en el nombre se limpia antes
  (`SafeFilename.ReplaceForbiddenChars`): una muestra `TK 110/20` queda
  `TK 110_20`. Sin eso, la barra dejaba solo `20.txt`.
- `HotFolderExporter.SafeTarget` termina de limpiar el nombre, comprueba que
  quede dentro de la carpeta y, si ya existe con otro contenido, agrega `_2`,
  `_3`… La comparación es por bytes, no por texto, para que funcione con
  cualquier codificación.
- Los bytes salen de `TemplateEncoding.GetBytes(template.Encoding, texto)`.
  Los formatos clásicos (sin plantilla) siguen en UTF-8.

Para cambiar el nombre o la codificación sin recompilar: copiar la plantilla a
`DataDir/hotfolder-templates/` con el mismo `name` y editar `filenameTemplate`,
`keepSpacesInFilename` o `encoding`.

El integrador puede agregar templates custom sin recompilar:
1. Crea un `.json` con la estructura `HotfolderTemplate`.
2. Lo deja en `DataDir/hotfolder-templates/`.
3. Restart del colector (o `/api/plugins/reload` cuando se agregue ese
   endpoint).
4. Configura la route del instrumento apuntando al template por Name.
