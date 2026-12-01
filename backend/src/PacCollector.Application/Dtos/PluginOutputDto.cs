using PacCollector.Domain.Entities;

namespace PacCollector.Application.Dtos;

// de donde salio un plugin: "builtin" (incluido en el programa) o "external"
// (agregado por el usuario). La ruta del archivo en el disco del servidor no viaja.
public sealed record PluginSourceDto(string Kind);

// UN PLUGIN TAL COMO LO VE LA PANTALLA (/api/plugins). Es una copia con forma propia
// de la entidad PluginInfo: antes viajaba la entidad tal cual.
public sealed record PluginOutputDto(
    string Id,
    string DisplayName,
    string Version,
    string Vendor,
    IReadOnlyList<string> SupportedTypes,
    PluginSourceDto Source,
    bool Enabled,
    // por donde recibe: "lims" (red), "print" (impresion) o "poll" (consulta)
    string Kind,
    bool IsBuiltin)
{
    public static PluginOutputDto FromEntity(PluginInfo p) => new(
        Id: p.Id,
        DisplayName: p.DisplayName,
        Version: p.Version,
        Vendor: p.Vendor,
        SupportedTypes: p.SupportedTypes.ToList(),
        Source: new PluginSourceDto(p.Source.Kind),
        Enabled: p.Enabled,
        Kind: p.Kind,
        IsBuiltin: p.IsBuiltin);
}
