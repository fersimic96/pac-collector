namespace PacCollector.Infrastructure.Network;

// que tan importante es una linea del registro de red
public enum NetLogLevel
{
    Debug,  // lo que se repite todo el tiempo (el aviso de cada equipo, una conexion sin datos): no se escribe
    Info,   // lo normal: llego un mensaje, se conecto un equipo
    Warn,   // algo a revisar, pero el programa sigue
    Error,  // algo fallo: un resultado que no se pudo guardar, un puerto que no se pudo abrir
}

// Por donde los conectores registran lo que pasa en la red. Antes era un texto
// suelto y todo quedaba como "informacion", tambien los errores; y el aviso
// periodico de cada equipo llenaba el registro. Ahora cada linea lleva su nivel.
// Sin nivel, es informacion.
public delegate void NetLog(string message, NetLogLevel level = NetLogLevel.Info);
