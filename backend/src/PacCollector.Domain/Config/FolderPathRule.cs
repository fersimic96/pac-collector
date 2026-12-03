namespace PacCollector.Domain.Config;

// que tiene de malo la forma en que esta escrita una carpeta, para el sistema donde corre el programa
public enum FolderPathProblem
{
    None,                // esta bien escrita
    WindowsPathOnUnix,   // es una carpeta de Windows ("C:\..." o "\\servidor\...") y el programa corre en Linux (o en Docker)
    UnixPathOnWindows,   // empieza con "/" y el programa corre en Windows
    NotAFullPath,        // no es una ruta completa: no se puede saber a que carpeta apunta
}

// Regla para saber si una carpeta que escribio el usuario esta escrita PARA EL SISTEMA
// DONDE CORRE EL PROGRAMA. No toca el disco: solo mira el texto.
//
// Hace falta porque el programa suele correr dentro de Docker, que por dentro es Linux,
// en una PC con Windows. Quien configura escribe la carpeta como la ve en Windows
// ("C:\lims\entrada"), y adentro de Docker esa carpeta no existe: la muestra no llega
// nunca a donde se la espera. FolderSafety mira otra cosa: si la carpeta es peligrosa.
public static class FolderPathRule
{
    // runsOnWindows: true si el programa corre en Windows; false en Linux, macOS o Docker
    public static FolderPathProblem Check(string? path, bool runsOnWindows)
    {
        var p = (path ?? string.Empty).Trim();
        if (p.Length == 0) return FolderPathProblem.NotAFullPath;

        var windows = IsWindowsPath(p);
        var unix = p.StartsWith('/');

        if (runsOnWindows)
        {
            if (windows) return FolderPathProblem.None;
            return unix ? FolderPathProblem.UnixPathOnWindows : FolderPathProblem.NotAFullPath;
        }
        if (unix) return FolderPathProblem.None;
        return windows ? FolderPathProblem.WindowsPathOnUnix : FolderPathProblem.NotAFullPath;
    }

    // "C:\algo", "C:/algo", o una carpeta de red "\\servidor\carpeta"
    public static bool IsWindowsPath(string path)
    {
        var p = path.Trim();
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        return p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/');
    }
}
