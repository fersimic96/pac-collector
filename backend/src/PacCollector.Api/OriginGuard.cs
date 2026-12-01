namespace PacCollector.Api;

// Decide si un pedido a la API viene de la propia pantalla.
//
// La API no tiene usuarios ni claves, y escucha solo en la propia PC. El riesgo
// que queda es que OTRA pagina abierta en un navegador de esta PC le haga
// pedidos. El navegador avisa de donde sale un pedido con el encabezado Origin:
//   - sin Origin: no lo mando una pagina (curl, el simulador, un test) -> se acepta
//   - Origin igual al sitio que sirve la API: es la propia pantalla -> se acepta
//   - Origin distinto: es otra pagina -> se rechaza
// Para desarrollar con el frontend en otro puerto se agrega su origen en la
// variable PAC_COLLECTOR_ALLOWED_ORIGINS (varios, separados por coma).
public static class OriginGuard
{
    public static bool IsAllowed(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin)) return true;

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri)) return false;

        // mismo sitio: mismo nombre y mismo puerto que el pedido
        var host = request.Host;
        var samePort = (host.Port ?? (request.IsHttps ? 443 : 80)) == originUri.Port;
        if (samePort && string.Equals(host.Host, originUri.Host, StringComparison.OrdinalIgnoreCase)) return true;

        var extra = Environment.GetEnvironmentVariable("PAC_COLLECTOR_ALLOWED_ORIGINS");
        if (string.IsNullOrWhiteSpace(extra)) return false;
        return extra.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(allowed => string.Equals(allowed.TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
    }
}
