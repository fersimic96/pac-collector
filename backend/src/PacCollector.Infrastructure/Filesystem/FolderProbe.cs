using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Filesystem;

// Mira que hay en el disco donde el usuario dice que esta una carpeta. Solo mira:
// no crea la carpeta ni escribe archivos de prueba, para no dejar nada en una
// carpeta que puede ser la que lee el LIMS.
public sealed class FolderProbe : IFolderProbe
{
    public FolderOnDisk Look(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) return FolderOnDisk.Exists;
            if (File.Exists(dir)) return FolderOnDisk.IsAFile;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // no se pudo mirar: se trata como si no estuviera
        }
        return FolderOnDisk.Missing;
    }
}
