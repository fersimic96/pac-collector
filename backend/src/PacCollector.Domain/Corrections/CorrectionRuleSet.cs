namespace PacCollector.Domain.Corrections;

// LAS REGLAS DE CORRECCION DE UN TIPO DE EQUIPO.
//
// Hay equipos cuyos valores no pueden ir al LIMS como salen: cada analito lleva
// una correccion que depende de DOS cosas, el analito y el punto de muestreo
// (el tanque o la linea de donde salio la muestra). Estas reglas dicen cual.
//
// Son datos, no codigo: se guardan en la base, con historial de versiones, y se
// editan desde la pantalla. Los factores se recalibran cada tanto y no puede
// hacer falta recompilar el programa para cambiarlos.
//
// En el codigo no se nombra a ningun equipo: un conjunto de reglas vale para el
// tipo de equipo que diga AnalyzerType.

// Un punto de muestreo y las formas aceptadas de escribirlo. El operador lo
// escribe a mano en el equipo, asi que el mismo punto llega de varias formas.
public sealed record SamplePointDefinition(string Id, IReadOnlyList<string> Names);

// La correccion de UN analito para uno o varios puntos de muestreo:
//     corregido = valor × Slope + Intercept, redondeado a Decimals
// Con Intercept en 0 es un factor simple. Points lleva identificadores de punto
// o "@GRUPO" para un grupo de puntos que comparten la regla.
public sealed record CorrectionRule(
    string Analyte,
    IReadOnlyList<string> Points,
    decimal Slope,
    decimal Intercept = 0m,
    // cuantos decimales lleva el corregido; null = los mismos que traia el valor del equipo
    int? Decimals = null);

// que hacer con un analito que tiene valor pero no tiene regla para ese punto
public enum MissingRulePolicy
{
    Hold,         // retener la muestra: no sale nada hasta que alguien lo revise
    PassThrough,  // dejar ese valor como lo mando el equipo
}

public sealed record CorrectionRuleSet
{
    public const string SampleIdentifierField = "sampleIdentifier";
    public const string GroupPrefix = "@";

    // a que tipo de equipo se aplican
    public required string AnalyzerType { get; init; }

    // con esto apagado el programa se comporta como si no hubiera reglas
    public bool Enabled { get; init; }

    // De que dato de la muestra sale el punto de muestreo: "sampleIdentifier" (el
    // identificador que se carga en el equipo) o la clave de un dato adicional
    // del mensaje, por ejemplo "LimsID".
    public string SamplePointField { get; init; } = SampleIdentifierField;

    public IReadOnlyList<SamplePointDefinition> Points { get; init; } = Array.Empty<SamplePointDefinition>();

    // puntos que comparten regla: "TANQUES" -> TK109, TK110...
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Groups { get; init; }
        = new Dictionary<string, IReadOnlyList<string>>();

    public IReadOnlyList<CorrectionRule> Rules { get; init; } = Array.Empty<CorrectionRule>();

    // Identificadores de muestra que no son ensayos (el mensaje de prueba del
    // equipo): no se corrigen ni se exportan.
    public IReadOnlyList<string> IgnoreSampleIds { get; init; } = Array.Empty<string>();

    public MissingRulePolicy WhenAnalyteHasNoRule { get; init; } = MissingRulePolicy.Hold;

    // los pone quien guarda: cada guardado es una version nueva
    public int Version { get; init; }
    public DateTimeOffset SavedAt { get; init; }

    // los identificadores de punto a los que se refiere una regla, con los grupos ya abiertos
    public IReadOnlyCollection<string> PointsOf(CorrectionRule rule)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var point in rule.Points)
        {
            if (point.StartsWith(GroupPrefix, StringComparison.Ordinal) && MembersOf(point[GroupPrefix.Length..]) is { } members)
                foreach (var member in members) ids.Add(member);
            else
                ids.Add(point);
        }
        return ids;
    }

    // los puntos de un grupo, o null si el grupo no existe. El nombre del grupo no
    // distingue mayusculas, venga de donde venga el diccionario.
    private IReadOnlyList<string>? MembersOf(string group)
    {
        foreach (var (name, members) in Groups)
            if (string.Equals(name, group, StringComparison.OrdinalIgnoreCase)) return members;
        return null;
    }

    // la regla de un analito para un punto, o null si no hay
    public CorrectionRule? RuleFor(string analyte, string pointId)
        => Rules.FirstOrDefault(r =>
            string.Equals(r.Analyte, analyte, StringComparison.Ordinal) && PointsOf(r).Contains(pointId));

    // Lo que tiene que cumplir un conjunto de reglas para poder guardarse. Devuelve
    // los problemas, en palabras para quien lo esta cargando; vacio si esta bien.
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(AnalyzerType)) problems.Add("falta el tipo de equipo");
        if (string.IsNullOrWhiteSpace(SamplePointField)) problems.Add("falta decir de qué dato sale el punto de muestreo");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var point in Points)
        {
            if (string.IsNullOrWhiteSpace(point.Id)) { problems.Add("hay un punto de muestreo sin identificador"); continue; }
            if (!ids.Add(point.Id)) problems.Add($"el punto de muestreo {point.Id} está repetido");
            if (point.Names.Count == 0) problems.Add($"el punto {point.Id} no tiene ninguna forma de escribirse");
            foreach (var name in point.Names)
            {
                var key = SamplePointMatcher.Normalize(name);
                if (key.Length == 0) { problems.Add($"el punto {point.Id} tiene un nombre vacío"); continue; }
                // el mismo nombre en dos puntos haria que toda muestra con ese nombre quede retenida
                if (names.TryGetValue(key, out var other) && !string.Equals(other, point.Id, StringComparison.OrdinalIgnoreCase))
                    problems.Add($"el nombre \"{name}\" figura en dos puntos: {other} y {point.Id}");
                else
                    names[key] = point.Id;
            }
        }

        foreach (var (group, members) in Groups)
        {
            if (string.IsNullOrWhiteSpace(group)) problems.Add("hay un grupo sin nombre");
            foreach (var member in members)
                if (!ids.Contains(member)) problems.Add($"el grupo {group} nombra un punto que no existe: {member}");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Analyte)) { problems.Add("hay una regla sin analito"); continue; }
            if (rule.Points.Count == 0) problems.Add($"la regla de {rule.Analyte} no dice para qué puntos vale");
            if (rule.Slope == 0m) problems.Add($"la regla de {rule.Analyte} tiene factor 0: daría siempre el mismo resultado");
            if (rule.Decimals is < 0 or > 10) problems.Add($"la regla de {rule.Analyte} pide una cantidad de decimales fuera de 0 a 10");
            foreach (var point in rule.Points)
            {
                if (point.StartsWith(GroupPrefix, StringComparison.Ordinal))
                {
                    if (MembersOf(point[GroupPrefix.Length..]) is null)
                        problems.Add($"la regla de {rule.Analyte} nombra un grupo que no existe: {point}");
                }
                else if (!ids.Contains(point))
                {
                    problems.Add($"la regla de {rule.Analyte} nombra un punto que no existe: {point}");
                }
            }
            // dos reglas del mismo analito para el mismo punto: no se sabria cual aplicar
            foreach (var pointId in PointsOf(rule))
                if (!seen.Add($"{rule.Analyte}\u0001{pointId}"))
                    problems.Add($"{rule.Analyte} tiene dos reglas para el punto {pointId}");
        }
        return problems.Distinct().ToList();
    }
}
