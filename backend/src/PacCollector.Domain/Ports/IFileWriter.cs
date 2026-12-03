using PacCollector.Domain.Entities;

namespace PacCollector.Domain.Ports;

public sealed record UnknownPayloadSaved(string Path);

// que paso al escribir el archivo de la carpeta destino de un equipo
public enum FolderWriteResult
{
    NotApplicable,  // el equipo tiene salida configurada, pero esta muestra no lleva archivo en ese formato
    Written,        // el archivo quedo en la carpeta
    NoFolder,       // el equipo todavia no tiene carpeta destino, o su salida esta desactivada
}

public interface IFileWriter
{
    // Escribe los archivos PROPIOS del programa (los de su carpeta de datos: el mensaje
    // original, el informe legible, la curva, el master). No toca la carpeta destino.
    Task WriteSampleArtifactsAsync(Sample sample, CancellationToken ct = default);

    // Escribe el archivo de la CARPETA DESTINO del equipo: la que se le configura y de
    // donde lo levanta el LIMS. Devuelve que paso. Si el equipo no tiene carpeta no
    // escribe nada y lo dice (NoFolder), para que la muestra quede en espera. Lanza una
    // excepcion si la carpeta esta configurada y no se pudo escribir.
    Task<FolderWriteResult> WriteToFolderAsync(Sample sample, CancellationToken ct = default);

    Task<UnknownPayloadSaved> WriteUnknownPayloadAsync(
        ReadOnlyMemory<byte> raw,
        string? analyzerType,
        string? sourceIp,
        string reason,
        DateTimeOffset receivedAt,
        CancellationToken ct = default);
}
