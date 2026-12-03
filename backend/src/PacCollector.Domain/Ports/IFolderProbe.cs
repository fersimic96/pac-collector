namespace PacCollector.Domain.Ports;

// que hay hoy en el disco donde el usuario dice que esta una carpeta
public enum FolderOnDisk
{
    Exists,   // la carpeta esta
    Missing,  // no hay nada con ese nombre
    IsAFile,  // con ese nombre hay un archivo, no una carpeta
}

// Contrato para mirar una carpeta en el disco SIN tocarla: no crea nada ni escribe
// archivos de prueba. La implementacion vive en Infrastructure.
//
// Se usa al guardar la carpeta destino de un equipo, para avisar si no existe (puede
// ser un error de tipeo) antes de que llegue la primera muestra.
public interface IFolderProbe
{
    FolderOnDisk Look(string dir);
}
