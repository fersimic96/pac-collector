namespace PacCollector.Domain.Ports;

// los dos tipos de plugin: Lims interpreta lo que llega por red, Print lo que
// llega por impresion
public enum PluginKind { Lims, Print }

// comprobante de un guardado, para poder deshacerlo. BackupToken identifica la
// copia del plugin anterior (si lo habia); solo lo entiende quien lo emitio.
public sealed record PluginSaveReceipt(
    PluginKind Kind,
    string PluginId,
    bool ReplacedPrevious,
    string? BackupToken);

// contrato para guardar y borrar las especificaciones de plugins agregadas por el
// usuario. No incluye los plugins que vienen dentro del programa: esos no se
// pueden borrar ni pisar en su origen.
public interface IPluginStorage
{
    // true si hay una especificacion guardada por el usuario con ese id
    bool Exists(PluginKind kind, string pluginId);

    // guarda la especificacion. Si ya habia una con ese id, la respalda antes.
    // Si falla, deja todo como estaba y lanza la excepcion.
    PluginSaveReceipt Save(PluginKind kind, string pluginId, string json);

    // deshace un Save: quita lo guardado y restaura el respaldo si lo habia.
    // No lanza excepciones.
    void Undo(PluginSaveReceipt receipt);

    void Delete(PluginKind kind, string pluginId);
}
