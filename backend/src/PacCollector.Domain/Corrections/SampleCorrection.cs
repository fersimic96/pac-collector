namespace PacCollector.Domain.Corrections;

// en que quedo una muestra despues de pasar por las reglas de correccion
public enum CorrectionStatus
{
    Corrected,  // se reconocio el punto de muestreo y se calcularon los valores corregidos
    Held,       // RETENIDA: no se pudo corregir con seguridad. Se guarda, pero no se exporta
    Excluded,   // no es un ensayo (el mensaje de prueba del equipo): no se corrige ni se exporta
}

// La correccion de un analito, con todo lo necesario para saber de donde salio
// el numero: lo que mando el equipo, lo que quedo y la regla que se uso.
public sealed record AppliedCorrection(
    string Analyte,
    // el valor tal como lo mando el equipo. NO se modifica nunca.
    string OriginalText,
    decimal Original,
    decimal Corrected,
    // el corregido como se escribe, ya con sus decimales
    string CorrectedText,
    decimal Slope,
    decimal Intercept,
    int Decimals);

// Lo que las reglas de correccion hicieron con una muestra. Va guardado en la
// muestra, al lado de los valores originales. Una muestra de un tipo de equipo
// sin reglas activas no lleva esto: Sample.Correction es null.
public sealed record SampleCorrection
{
    public required CorrectionStatus Status { get; init; }

    // el punto de muestreo reconocido (su identificador), o null si no se reconocio
    public string? SamplePoint { get; init; }

    // el texto donde se busco el punto, tal como lo escribio el operador
    public string? SamplePointText { get; init; }

    // true si el punto no salio del texto: alguien lo asigno a mano desde la pantalla
    public bool AssignedByHand { get; init; }

    // con que version del conjunto de reglas se calculo
    public int RuleSetVersion { get; init; }

    // por que quedo retenida o excluida, en palabras para quien la mira
    public string? Reason { get; init; }

    public IReadOnlyList<AppliedCorrection> Applied { get; init; } = Array.Empty<AppliedCorrection>();

    // una muestra retenida o excluida se guarda, pero no se exporta
    public bool BlocksExport => Status is CorrectionStatus.Held or CorrectionStatus.Excluded;
}
