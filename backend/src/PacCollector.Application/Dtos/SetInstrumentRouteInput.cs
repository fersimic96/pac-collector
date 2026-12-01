namespace PacCollector.Application.Dtos;

// cambio pedido sobre la ruta de exportacion de un equipo.
// En cada campo: null = no tocar lo que habia; texto vacio = borrarlo.
public sealed record SetInstrumentRouteInput(
    string Serial,
    string? HotFolderFormat = null,
    string? HotFolderDir = null,
    string? Alias = null,
    string? HotFolderTemplate = null);
