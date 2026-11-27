namespace PacCollector.Infrastructure.Plugins.Builtin;

public sealed class PacFieldSpec
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Group { get; set; } = "";

    public PacFieldSpec() { }
    public PacFieldSpec(string key, string label, string unit, string group)
    {
        Key = key;
        Label = label;
        Unit = unit;
        Group = group;
    }
}

// Formato "dataDictionary": en que clave del mensaje esta cada dato de la muestra.
// Antes estos nombres estaban escritos en el codigo del plugin: un equipo que
// llamara distinto a un campo obligaba a cambiar el programa. Los valores de
// fabrica son los de los Opti clasicos.
public sealed class PacFieldMap
{
    public string Serial { get; set; } = "AnalyzerSerialNumber";
    public string SampleId { get; set; } = "SampleIdentifier";
    public string Operator { get; set; } = "OperatorId";
    public string Program { get; set; } = "ProgramName";

    // la fecha y la hora vienen en dos campos; se unen con un espacio y se leen con estos formatos
    public string StartDate { get; set; } = "StartRunDate";
    public string StartTime { get; set; } = "StartRunTime";
    public string EndDate { get; set; } = "EndRunDate";
    public string EndTime { get; set; } = "EndRunTime";
    public List<string> DateTimeFormats { get; set; } = new() { "d MMM yyyy H:mm", "d MMM yyyy HH:mm" };

    public string Ibp { get; set; } = "IBP";
    public string Fbp { get; set; } = "FBP";
    public string Residue { get; set; } = "Residue";
    public string Recovery { get; set; } = "Recovery";
    public string FbpVolume { get; set; } = "FBPvolume";
    public string EndOfTest { get; set; } = "EndOfTest";
    public string Alarm { get; set; } = "DuringRunAlarm";

    // clave donde el equipo dice en que unidad informa las temperaturas (no es un resultado:
    // sigue figurando entre los datos adicionales)
    public string TemperatureUnit { get; set; } = "TemperatureUnit";

    // los puntos de la curva: una clave por punto, este prefijo seguido del porcentaje
    public string CurvePrefix { get; set; } = "Recovered_";

    // las claves que tienen lugar propio en la muestra (no van a "datos adicionales")
    public IEnumerable<string> All() => new[]
    {
        Serial, SampleId, Operator, Program, StartDate, StartTime, EndDate, EndTime,
        Ibp, Fbp, Residue, Recovery, FbpVolume, EndOfTest, Alarm,
    }.Where(k => !string.IsNullOrWhiteSpace(k));
}

// Especificacion de un equipo PAC que entrega por red. Se carga desde un archivo
// .json: los incluidos en el programa, o los que el usuario deja en plugins/lims/.
// Dice como se llama el equipo, como viene armado su mensaje y donde esta cada dato.
// describe la forma del mensaje JSON de un equipo, para que el interprete
// sepa donde buscar cada dato sin tener nada escrito a mano en el codigo.
public sealed class PacMessageFormat
{
    // "dataDictionary": un objeto con todos los datos como clave/valor (Opti clasicos).
    // "labelValueList": un objeto de datos generales y una lista de resultados
    //                   {etiqueta, unidad, valor} (OptiFuel).
    public string Layout { get; set; } = "dataDictionary";

    // dataDictionary: nombre del objeto que contiene los datos
    public string DataObject { get; set; } = "DataDictionary";

    // dataDictionary: en que clave esta cada dato de la muestra
    public PacFieldMap Fields { get; set; } = new();

    // campo del mensaje, fuera de los datos, que dice el tipo de equipo
    public string TypeField { get; set; } = "AnalyzerType";

    // labelValueList: nombres del objeto de datos generales, de la lista y de sus tres campos
    public string MetadataObject { get; set; } = "MetadataLst";
    public string DataList { get; set; } = "DataLst";
    public string LabelField { get; set; } = "Label";
    public string ValueField { get; set; } = "Value";
    public string UnitField { get; set; } = "Unit";

    // labelValueList: en que campo de los datos generales esta cada dato de la muestra
    public string SerialField { get; set; } = "InstrumentSN";
    public string SampleIdField { get; set; } = "SampleID";
    public string OperatorField { get; set; } = "Operator";
    public string ProgramField { get; set; } = "FuelType";
    public string StartTimeField { get; set; } = "StartTime";

    // labelValueList: etiquetas de la lista que son el punto inicial y final de ebullicion
    public string IbpLabel { get; set; } = "IBP";
    public string FbpLabel { get; set; } = "FBP";

    public bool IsLabelValueList => string.Equals(Layout, "labelValueList", StringComparison.OrdinalIgnoreCase);
}

public sealed class PacInstrumentSpec
{
    public string PluginId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string AnalyzerType { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Version { get; set; } = "";
    public List<PacFieldSpec> FieldSpecs { get; set; } = new();

    // true si el equipo hace ensayos de destilacion (lleva el archivo de texto clasico de LIMS)
    public bool Distillation { get; set; }

    // como mostrar las muestras de este equipo (ver InstrumentTypePresentation)
    public string Visualization { get; set; } = "";
    public List<string> PrimaryKeys { get; set; } = new();
    public string PrimaryLabel { get; set; } = "";
    public string PrimaryUnit { get; set; } = "";

    // como viene armado el mensaje de este equipo. Si falta, es el formato
    // clasico de los Opti: todo dentro de "DataDictionary".
    public PacMessageFormat Message { get; set; } = new();

    public PacInstrumentSpec() { }
    public PacInstrumentSpec(
        string pluginId,
        string displayName,
        string analyzerType,
        string vendor,
        string version,
        IReadOnlyList<PacFieldSpec> fieldSpecs)
    {
        PluginId = pluginId;
        DisplayName = displayName;
        AnalyzerType = analyzerType;
        Vendor = vendor;
        Version = version;
        FieldSpecs = fieldSpecs.ToList();
    }
}
