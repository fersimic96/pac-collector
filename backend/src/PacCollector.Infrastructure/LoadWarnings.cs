namespace PacCollector.Infrastructure;

// AVISOS DE LO QUE SE CARGA AL ARRANCAR: una ficha de plugin o una plantilla que
// se saltea porque esta mal escrita.
//
// Antes iban a la consola, y nadie los veia: el archivo malo quedaba ignorado en
// silencio. Ahora van a donde diga Sink. El programa lo apunta a su registro al
// arrancar (Program.cs), asi figuran en el archivo de logs y en la pantalla Logs.
// Mientras nadie lo apunte (los tests, las herramientas de consola), sigue yendo a
// la consola.
public static class LoadWarnings
{
    public static Action<string> Sink { get; set; } = WriteToConsole;

    public static void Report(string message)
    {
        // avisar no puede romper la carga
        try { Sink(message); }
        catch { WriteToConsole(message); }
    }

    private static void WriteToConsole(string message) => Console.Error.WriteLine(message);
}
