using System.Text;

namespace PacCollector.Infrastructure.Hotfolder;

// La codificacion con la que una plantilla escribe su archivo: como se convierte
// cada letra en bytes. Para letras sin acento y numeros da lo mismo cualquiera;
// cambia con "ñ", acentos y "°".
//
//   "utf-8"        -> "ñ" son dos bytes (C3 B1). Sin marca al principio.
//   "utf-8-bom"    -> igual, con la marca de tres bytes (EF BB BF) al principio.
//   "windows-1252" -> "ñ" es un byte (F1). Es la que usa IRIS.
//
// Una letra que la codificacion no tiene no impide escribir el archivo: en
// windows-1252 se cambia por la mas parecida si la hay (la beta griega queda "ß")
// y si no, por "?" (un caracter chino). Es lo mismo que hace Windows.
public static class TemplateEncoding
{
    public const string KnownNames = "'utf-8', 'utf-8-bom', 'windows-1252'";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly byte[] Utf8Mark = [0xEF, 0xBB, 0xBF];

    // windows-1252 no viene cargada por defecto en .NET: se pide al proveedor de
    // codificaciones de Windows, que si viene con .NET
    private static readonly Lazy<Encoding> Windows1252 = new(() => CodePagesEncodingProvider.Instance.GetEncoding(1252)!);

    public static bool IsKnown(string? name) => Normalize(name) is "utf-8" or "utf-8-bom" or "windows-1252";

    // los bytes que van al archivo. Un nombre desconocido se trata como "utf-8";
    // el que carga las plantillas ya lo rechazo antes.
    public static byte[] GetBytes(string? name, string text)
        => Normalize(name) switch
        {
            "windows-1252" => Windows1252.Value.GetBytes(text),
            "utf-8-bom" => [.. Utf8Mark, .. Utf8NoBom.GetBytes(text)],
            _ => Utf8NoBom.GetBytes(text),
        };

    private static string Normalize(string? name)
        => (name ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "" or "utf-8" or "utf8" => "utf-8",
            "utf-8-bom" or "utf8-bom" => "utf-8-bom",
            "windows-1252" or "cp1252" or "1252" => "windows-1252",
            var other => other,
        };
}
