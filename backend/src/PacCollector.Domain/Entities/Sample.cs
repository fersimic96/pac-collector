// ═════════════════════════════════════════════════
// ENTIDAD Sample — representa UNA muestra analítica (un análisis de combustible).
// Es el dato central del sistema: todo el pipeline existe para producir uno de estos
// y guardarlo. Vive en Domain porque describe QUÉ es una muestra, sin saber cómo
// llega por la red ni cómo se guarda en disco.
// ═════════════════════════════════════════════════
using PacCollector.Domain.Corrections;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Entities;

// Los resultados de un ensayo de DESTILACION. Solo lo tienen las muestras de
// equipos que destilan: en las demas, Sample.Distillation es null. Antes estos
// campos estaban sueltos en todas las muestras, tambien en las de un equipo de
// punto de nube o de viscosidad.
public sealed record DistillationData
{
    public double? Ibp { get; init; }        // punto inicial de ebullicion
    public double? Fbp { get; init; }        // punto final de ebullicion
    public double? Residue { get; init; }    // residuo
    public double? Recovery { get; init; }   // recuperacion
    public double? FbpVolume { get; init; }  // volumen al punto final
    public DistillationCurve Curve { get; init; } = DistillationCurve.Empty();

    public bool IsEmpty => Ibp is null && Fbp is null && Residue is null && Recovery is null && FbpVolume is null && Curve.IsEmpty;
}

// De donde salio la muestra: el mensaje tal como llego del equipo y por donde vino.
// No es un resultado del ensayo: por eso va aparte de los datos de la muestra.
public sealed record SampleOrigin
{
    // el mensaje original, como texto
    public string RawText { get; init; } = string.Empty;
    // en que formato esta: "json", o "xml" (el OptiDist entrega XML)
    public string RawFormat { get; init; } = "json";
    // desde que direccion llego
    public string? SourceIp { get; init; }
    // huella (SHA-256 en hexadecimal) del mensaje tal como llego. Dos mensajes
    // identicos tienen la misma huella: sirve para detectar repetidos.
    public string ContentHash { get; init; } = string.Empty;
    // por que camino llego: "lims" (red), "print" (impresion) o "poll" (consulta).
    // Vacio en las muestras guardadas antes de que se anotara.
    public string Channel { get; init; } = string.Empty;
}

// Una muestra NO se modifica despues de creada: es un record con propiedades de
// solo inicio. Para cambiar un dato se hace una copia con "with". No se puede
// crear sin numero de serie ni sin tipo de equipo (son "required"), y antes de
// guardarla se revisa con Validate().
//
// La arma el plugin que interpreta el mensaje.
public sealed record Sample
{
    public string Uuid { get; init; } = string.Empty;              // id unico interno (lo generamos nosotros)
    public required AnalyzerSerial Serial { get; init; }           // numero de serie del equipo, ya validado
    public required string AnalyzerType { get; init; }             // tipo de equipo: "OptiPMD", "OptiDist"...
    public string SampleIdentifier { get; init; } = string.Empty;  // id de la muestra segun el equipo

    public string? Operator { get; init; }   // quien opero el equipo
    public string? Program { get; init; }    // metodo o programa de analisis

    public DateTimeOffset? StartAt { get; init; }   // cuando empezo el analisis
    public DateTimeOffset? EndAt { get; init; }     // cuando termino

    public bool? EndOfTest { get; init; }       // ¿el ensayo termino completo?
    public ulong? AlarmBitmask { get; init; }   // banderas de alarmas (bit a bit)

    // ── resultados ──────────────────────────────────────────────────────────
    // Los de destilacion, en su propio objeto; null si el equipo no destila o no los mando.
    public DistillationData? Distillation { get; init; }

    // Los demas resultados y datos que mando el equipo, por clave, como texto tal como
    // llegaron. La unidad de cada uno esta en Units; el valor numerico se pide con NumberOf.
    public SortedDictionary<string, string> Extra { get; init; } = new(StringComparer.Ordinal);

    // La unidad de cada resultado, por clave. Manda la que informo el equipo; si el equipo
    // no informa unidad, es la que declara la especificacion de ese tipo de equipo. Asi el
    // residuo puede ser mililitros en un equipo y porcentaje en otro sin confundirse.
    public SortedDictionary<string, string> Units { get; init; } = new(StringComparer.Ordinal);

    // ── de donde salio ──────────────────────────────────────────────────────
    public SampleOrigin Origin { get; init; } = new();
    public DateTimeOffset ReceivedAt { get; init; }     // cuando la recibimos nosotros

    // cosas del mensaje que no se pudieron leer bien (un valor que no es un numero,
    // un punto de la curva fuera de rango). La muestra se guarda igual, con el aviso.
    public List<string> Warnings { get; init; } = new();

    // true si es un ensayo de destilacion: lleva el archivo de texto clasico de LIMS.
    // Lo marca el plugin que interpreto el mensaje, segun su especificacion.
    public bool IsDistillation { get; init; }

    // ── correccion ──────────────────────────────────────────────────────────
    // Lo que las reglas de correccion hicieron con esta muestra: valores
    // corregidos, o por que quedo retenida. null si el tipo de equipo no tiene
    // reglas activas. Los valores de arriba (Extra) son SIEMPRE los que mando el
    // equipo; los corregidos estan aca adentro.
    public SampleCorrection? Correction { get; init; }

    // true si la muestra se guarda pero no se exporta: esta retenida, o no es un ensayo
    public bool IsHeldFromExport => Correction?.BlocksExport == true;

    // LA VISTA PARA INFORMAR: una copia de la muestra con los valores corregidos en
    // lugar de los originales. Es lo unico que se le pasa a quien escribe los
    // archivos de salida: asi hay un solo lugar que decide que valor sale, y los
    // formatos y las plantillas no necesitan saber que existe una correccion.
    //
    // Una muestra sin correccion se devuelve tal cual.
    public Sample ForReporting()
    {
        if (Correction is not { Status: CorrectionStatus.Corrected, Applied.Count: > 0 } correction) return this;

        var extra = new SortedDictionary<string, string>(Extra, StringComparer.Ordinal);
        var reported = this;
        foreach (var applied in correction.Applied)
        {
            extra[applied.Analyte] = applied.CorrectedText;
            // el punto inicial y el final tambien viajan sueltos, fuera de Extra: si se
            // corrigen, tienen que salir corregidos por los dos lados
            if (string.Equals(applied.Analyte, "IBP", StringComparison.OrdinalIgnoreCase) && Ibp is not null)
                reported = reported with { Ibp = (double)applied.Corrected };
            else if (string.Equals(applied.Analyte, "FBP", StringComparison.OrdinalIgnoreCase) && Fbp is not null)
                reported = reported with { Fbp = (double)applied.Corrected };
        }
        return reported with { Extra = extra };
    }

    // ── atajos ──────────────────────────────────────────────────────────────
    // Leen y escriben dentro de Distillation y de Origin. Existen para que armar y
    // leer una muestra siga siendo simple; el dato vive en un solo lugar.
    //
    // Al crear: poner un valor de destilacion crea el objeto Distillation; poner
    // null o una curva vacia sobre una muestra que no lo tiene, no lo crea.

    public double? Ibp
    {
        get => Distillation?.Ibp;
        init { if (value is not null || Distillation is not null) Distillation = (Distillation ?? new()) with { Ibp = value }; }
    }

    public double? Fbp
    {
        get => Distillation?.Fbp;
        init { if (value is not null || Distillation is not null) Distillation = (Distillation ?? new()) with { Fbp = value }; }
    }

    public double? Residue
    {
        get => Distillation?.Residue;
        init { if (value is not null || Distillation is not null) Distillation = (Distillation ?? new()) with { Residue = value }; }
    }

    public double? Recovery
    {
        get => Distillation?.Recovery;
        init { if (value is not null || Distillation is not null) Distillation = (Distillation ?? new()) with { Recovery = value }; }
    }

    public double? FbpVolume
    {
        get => Distillation?.FbpVolume;
        init { if (value is not null || Distillation is not null) Distillation = (Distillation ?? new()) with { FbpVolume = value }; }
    }

    public DistillationCurve Curve
    {
        get => Distillation?.Curve ?? DistillationCurve.Empty();
        init
        {
            var curve = value ?? DistillationCurve.Empty();
            if (!curve.IsEmpty || Distillation is not null) Distillation = (Distillation ?? new()) with { Curve = curve };
        }
    }

    public string RawJson
    {
        get => Origin.RawText;
        init => Origin = Origin with { RawText = value ?? string.Empty };
    }

    public string RawFormat
    {
        get => Origin.RawFormat;
        init => Origin = Origin with { RawFormat = string.IsNullOrEmpty(value) ? "json" : value };
    }

    public string? SourceIp
    {
        get => Origin.SourceIp;
        init => Origin = Origin with { SourceIp = value };
    }

    public string ContentHash
    {
        get => Origin.ContentHash;
        init => Origin = Origin with { ContentHash = value ?? string.Empty };
    }

    public string Channel
    {
        get => Origin.Channel;
        init => Origin = Origin with { Channel = value ?? string.Empty };
    }

    // el valor de un resultado como numero, o null si no esta o no es un numero
    public double? NumberOf(string key)
        => Extra.TryGetValue(key, out var text) && PacNumber.TryParse(text, out var number) ? number : null;

    // Lo minimo que tiene que cumplir una muestra para guardarse. Devuelve los
    // problemas; vacio si esta bien.
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Serial.AsString)) problems.Add("no tiene número de serie del equipo");
        if (string.IsNullOrWhiteSpace(AnalyzerType)) problems.Add("no tiene tipo de equipo");
        if (ReceivedAt == default) problems.Add("no tiene fecha de recepción");
        foreach (var (name, value) in new[] { ("IBP", Ibp), ("FBP", Fbp), ("residuo", Residue), ("recuperación", Recovery), ("volumen al FBP", FbpVolume) })
            if (value is { } v && !double.IsFinite(v)) problems.Add($"{name} no es un número válido");
        if (StartAt is { } start && EndAt is { } end && end < start) problems.Add("la hora de fin es anterior a la de inicio");
        return problems;
    }

    // Lo que le falta a un ensayo para estar completo. No impide guardarlo: son
    // avisos para quien mira la muestra. Hoy revisa una cosa: un ensayo de
    // destilacion tiene que traer la curva. (El informe impreso del OptiDist se
    // guardaba sin curva ni punto final y sin ningun aviso.)
    public IReadOnlyList<string> CompletenessWarnings()
    {
        var warnings = new List<string>();
        if (IsDistillation && Curve.IsEmpty)
            warnings.Add(Fbp is null
                ? "el ensayo es de destilación y llegó sin la curva ni el punto final (FBP)"
                : "el ensayo es de destilación y llegó sin la curva");
        return warnings;
    }

    // true si esta muestra es el mismo ensayo que "stored" pero trae lo que a la
    // guardada le falta: la guardada es una destilacion sin curva y esta la tiene.
    // Pasa cuando un equipo entrega el mismo ensayo por dos caminos y el primero
    // en llegar es el incompleto (el informe impreso del OptiDist).
    public bool Completes(Sample stored)
        => stored.IsDistillation && stored.Curve.IsEmpty && !Curve.IsEmpty;

    // corto a proposito: el texto automatico de un record incluiria el mensaje original entero
    public override string ToString() => $"Sample {Serial.AsString}/{SampleIdentifier} ({AnalyzerType})";
}
