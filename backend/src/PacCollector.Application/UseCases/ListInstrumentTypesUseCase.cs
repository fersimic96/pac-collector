using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// un campo de un tipo de equipo: como se llama para la persona y en que unidad viene
public sealed record FieldDescriptionDto(string Label, string Unit, string Group);

// como mostrar las muestras de un tipo de equipo
public sealed record InstrumentTypeDto(
    string AnalyzerType,
    string DisplayName,
    // "distillation", "scalar", "dual", "composition" o "none"
    string Visualization,
    // nombres posibles del campo del resultado principal, en orden de preferencia
    IReadOnlyList<string> PrimaryKeys,
    string PrimaryLabel,
    string PrimaryUnit,
    IReadOnlyDictionary<string, FieldDescriptionDto> Fields);

// La unica tabla "tipo de equipo -> como se muestra". Sale de las especificaciones
// de los plugins: sumar un equipo es sumar una especificacion, sin tocar pantallas.
public sealed class ListInstrumentTypesUseCase
{
    private readonly IPluginRegistry _plugins;

    public ListInstrumentTypesUseCase(IPluginRegistry plugins) => _plugins = plugins;

    public IReadOnlyList<InstrumentTypeDto> Execute()
        => _plugins.DescribeTypes()
            .Select(t => new InstrumentTypeDto(
                t.AnalyzerType,
                t.DisplayName,
                t.Presentation.Visualization,
                t.Presentation.PrimaryKeys,
                t.Presentation.PrimaryLabel,
                t.Presentation.PrimaryUnit,
                t.Fields.ToDictionary(
                    f => f.Key,
                    f => new FieldDescriptionDto(f.Value.Label, f.Value.Unit, f.Value.Group),
                    StringComparer.Ordinal)))
            .ToList();
}
