namespace PacCollector.Domain.Config;

// unica regla para decidir si una carpeta elegida por el usuario es peligrosa
// como destino de escritura. La usan la configuracion general, la de cada equipo
// y las rutas de exportacion.
//
// No toca el disco: solo mira el texto de la ruta. Por eso rechaza cualquier
// ruta con ".." (no se puede saber a donde apunta sin resolverla).
public static class FolderSafety
{
    // carpetas de sistema de Windows: se rechazan ellas y todo lo que cuelga,
    // en cualquier unidad y sin distinguir mayusculas
    private static readonly string[] WindowsSystemFolders =
    {
        "windows", "program files", "program files (x86)",
    };

    // carpetas de sistema de Linux/macOS: se rechazan ellas y todo lo que cuelga
    private static readonly string[] UnixSystemTrees =
    {
        "/etc", "/sys", "/proc", "/dev", "/boot", "/bin", "/sbin", "/usr", "/System",
    };

    // carpetas que se rechazan solo si son exactamente esas (adentro vive el
    // usuario, por ejemplo /Users/ana/datos es valida)
    private static readonly string[] UnixExactFolders =
    {
        "/Library", "/Applications", "/Users", "/home", "/var",
    };

    public static bool IsUnsafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;

        var p = path.Trim().Replace('\\', '/');
        while (p.Length > 1 && p.EndsWith('/')) p = p[..^1];

        if (p == "/") return true;

        foreach (var segment in p.Split('/'))
            if (segment == "..") return true;

        // ruta de Windows con letra de unidad: "C:" o "C:/algo"
        if (p.Length >= 2 && char.IsAsciiLetter(p[0]) && p[1] == ':')
        {
            if (p.Length == 2) return true;                 // raiz de la unidad
            if (p[2] != '/') return true;                   // "C:algo": relativa a la unidad, ambigua
            var rest = p[3..];
            foreach (var folder in WindowsSystemFolders)
                if (IsSameOrUnder(rest, folder, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        foreach (var tree in UnixSystemTrees)
            if (IsSameOrUnder(p, tree, StringComparison.Ordinal)) return true;
        foreach (var exact in UnixExactFolders)
            if (string.Equals(p, exact, StringComparison.Ordinal)) return true;

        return false;
    }

    private static bool IsSameOrUnder(string path, string folder, StringComparison cmp)
        => path.Equals(folder, cmp) || path.StartsWith(folder + "/", cmp);
}
