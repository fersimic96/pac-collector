namespace PacCollector.Infrastructure.Hotfolder;

// spec declarativo de un formato de output para hotfolder.
// Permite definir templates de archivo sin compilar — el integrador agrega
// formatos nuevos drop-eando un .json en DataDir/hotfolder-templates/.
//
// El renderer evalua cada linea del template substituyendo tokens segun el
// Sample. Soporta:
//   - Tokens: {Path[:format][|fallback1|fallback2|...|literal]}
//     Path: Serial, AnalyzerType, SampleIdentifier, Operator, Program,
//           Ibp, Fbp, Residue, Recovery, FbpVolume, EndOfTest,
//           StartAt, EndAt, ReceivedAt, SourceIp, Alias,
//           Extra.<key>
//     format: .NET format string ("F1", "yyyy-MM-ddTHH:mm:ss.000", "D4", "R")
//     fallback: otro path o literal si no hay match
//
//   - Lineas condicionales: prefijo "?{Path}?" — solo emite si Path es no-null/no-empty
//     Ej: "?{Operator}?OperatorId;{Operator}" — emite la linea solo si hay operator
//
//   - {Curve.ForEach: <row-template>} — expande a N lineas, una por punto de la curva.
//     Dentro del row-template estan disponibles: {PctRecovered}, {PctLabel} (= "5%" o "12.5%"),
//     {PctPadded4} (= "0005"), {TemperatureC} (con format opcional).
//
//   - {Extra.ForEach: <row-template>} — expande a N lineas, una por entrada del dict Extra.
//     Dentro del row-template estan disponibles: {Key}, {Value}.
//
//   - Valores del equipo divididos: un formato que termina en "/divisor" divide antes de
//     escribir. {Extra.CommonResultData.lRecovery:F1/1000} escribe 96.6 si el equipo mando
//     96600. Si el equipo marco "sin dato", el token no resuelve y se usa el reemplazo:
//     {Extra.CommonResultData.lRecovery:F1/1000|NaN}.
//
//   - Listas de valores del equipo (las curvas del OptiDist):
//     {Array.<lista>[n]:formato} — la posicion n. Ej: {Array.DistData.alVapTempCorrected_bin[5]:F1/1000|NaN}
//     {Array.ForEach.<lista>:<row-template>} — una linea por cada valor con dato; adentro
//     estan {Value} (con formato) e {Index}. Si no hay ningun valor no escribe ninguna linea.
public sealed class HotfolderTemplate
{
    public string Name { get; set; } = "";
    public string FilenameTemplate { get; set; } = "{Serial}_{SampleIdentifier}_{StartAt:yyyyMMdd_HHmm}.txt";

    // Con que codificacion se escribe el archivo:
    //   "utf-8"        -> UTF-8 sin marca al principio (lo de siempre)
    //   "utf-8-bom"    -> UTF-8 con la marca de tres bytes al principio
    //   "windows-1252" -> la de Windows en español, la que usa IRIS. Una "ñ" ocupa un byte.
    // Solo cambia el resultado cuando hay acentos, eñes o el simbolo de grados.
    public string Encoding { get; set; } = "utf-8";

    // true: el nombre del archivo conserva los espacios ("Tk 110.txt", como IRIS).
    // false (lo de siempre): los espacios pasan a ser "_" ("Tk_110.txt").
    public bool KeepSpacesInFilename { get; set; }

    // CRLF | LF (default LF)
    public string LineEnding { get; set; } = "LF";

    // si true, una linea sin contenido renderizado tampoco emite el line-ending
    // (util para evitar lineas vacias residuales tras condiciones falladas)
    public bool TrimEmptyLines { get; set; }

    // Como se protege cada valor que viene del equipo al ponerlo en una linea. Un
    // operador "Apellido, Nombre" o un identificador con un salto de linea no
    // pueden correr las columnas ni partir la fila.
    //   "csv"  -> va entre comillas si trae el separador (csvDelimiter), comillas o un salto de linea
    //   "line" -> los saltos de linea pasan a ser un espacio (archivos de un dato por linea)
    //   "none" -> se escribe tal cual
    // Solo afecta a los valores; el texto fijo de la plantilla no se toca.
    public string ValueEscaping { get; set; } = "line";
    // el separador de columnas, cuando valueEscaping es "csv"
    public string CsvDelimiter { get; set; } = ";";

    // Tipos de equipo para los que esta plantilla ES el archivo de texto de LIMS. Cuando un
    // equipo de uno de esos tipos tiene elegido el formato "LIMS", se escribe con esta
    // plantilla en lugar del texto clasico. Ejemplo: ["OptiDist"]. Vacio: no reemplaza nada
    // y solo se usa si la ruta del equipo la nombra.
    public List<string> LimsDefaultFor { get; set; } = new();

    // Condicion para que la plantilla sirva para una muestra: un texto con tokens que tiene
    // que dar algo. Ejemplo: "{Extra.CommonResultData.chSerialNumber}" solo da texto en las
    // muestras que el OptiDist entrego por consulta; en su informe impreso queda vacio y se
    // usa el texto clasico. Sin condicion, sirve para todas.
    public string? OnlyIf { get; set; }

    // lineas del archivo, en orden. Cada una puede ser literal, tener tokens,
    // condicional con prefijo "?{X}?", o ForEach especial.
    public List<string> Lines { get; set; } = new();
}
