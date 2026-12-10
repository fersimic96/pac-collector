# LIMS Ethernet — protocolo de comunicación de equipos PAC

## Propósito de este documento

Documentar el wire format del protocolo "LIMS Ethernet" que los equipos PAC
emiten cuando el operador activa en el firmware del equipo la opción de salida
**"LIMS Ethernet"**.

Equipos que PAC Collector recibe por este protocolo: OptiFuel, OptiPMD, OptiCPP,
OptiFZP, OptiFPP, OptiMPP y OptiMVD. El OptiFuel lo usa con dos diferencias, que
están en la sección "Variante del OptiFuel". El OptiDist y el OptiFlash no entran
por acá: se leen por consulta (ver [optidist-xml.md](./optidist-xml.md)).

Esta documentación es necesaria para cualquier integrador que quiera consumir
los datos que el equipo emite vía esa opción de output.

## Especificación del protocolo

### Topología y roles

El protocolo es de tipo "discovery + sesión", con dos planos desacoplados:

- **Plano de control** (UDP, puerto 3000): el equipo se anuncia, el colector
  responde con sus coordenadas TCP.
- **Plano de datos** (TCP, puerto del ACK, típicamente 9980): el equipo
  inicia la conexión y envía el resultado del ensayo serializado en JSON.

El **equipo PAC** es el lado activo del descubrimiento (envía beacon y abre
TCP). El **colector** (server LIMS) es pasivo: bindea ambos puertos y espera.

### Secuencia completa

```
┌─────────────┐                                  ┌─────────────────┐
│  Equipo PAC │                                  │ Colector (LIMS) │
│             │                                  │ bind UDP 3000    │
│             │                                  │ bind TCP 9980    │
│             │                                  │                  │
│ start ensayo│                                  │                  │
│             │ ─── beacon UDP :3000 ──────────► │                  │
│             │     [0x01, 0x02, 0x03]           │                  │
│             │                                  │                  │
│             │ ◄─── ACK UDP unicast ──────────  │                  │
│             │      "ACK <ip> <port>"           │                  │
│             │                                  │                  │
│             │ ─── TCP SYN → <ip>:<port> ─────► │                  │
│             │ ──── JSON payload + \0 ────────► │                  │
│             │                                  │                  │
│             │ ◄─── JSON response ────────────  │                  │
│             │      {Error, SaveCheckSum}       │                  │
│             │                                  │                  │
│             │ ─── TCP FIN ───────────────────► │                  │
└─────────────┘                                  └─────────────────┘
```

### 1. Beacon (UDP)

- **Transporte**: UDP
- **Puerto destino**: 3000
- **Dirección**: típicamente broadcast a la subred del lab; algunos firmwares
  permiten dirigirlo a una IP fija.
- **Payload exacto**: 3 bytes binarios — `0x01 0x02 0x03`
- **Cadencia**: enviado al iniciar el ensayo y, según firmware, repetido cada
  ~5–10 s hasta recibir ACK válido.

### 2. ACK (UDP unicast)

- **Transporte**: UDP
- **Puerto destino**: el puerto efímero desde el que el equipo envió el beacon
  (extraído del `addr` del recvfrom).
- **Payload**: string ASCII con tres tokens separados por espacio:

  ```
  ACK <server_ip> <tcp_port>
  ```

  Ejemplo:
  ```
  ACK 192.168.100.50 9980
  ```

  Codificación: UTF-8 plano (es ASCII de hecho — no hay caracteres fuera del
  rango 0–127). Sin null terminator, sin `\r\n`, sin length prefix. La
  longitud del payload la da el header UDP.

  Hexadecimal del ejemplo anterior (23 bytes):
  ```
  41 43 4B 20 31 39 32 2E 31 36 38 2E 31 30 30 2E
  35 30 20 39 39 38 30
  ```

### 3. Sesión TCP

- **Transporte**: TCP
- **Iniciador**: el equipo PAC abre la conexión hacia `<server_ip>:<tcp_port>`
  indicados en el ACK.
- **Payload del equipo → colector**: JSON UTF-8 terminado con un byte `0x00`
  (NUL). El equipo cierra la mitad write de la conexión tras enviarlo.
- **Forma del JSON**: estructura `DataDictionary` con campos del ensayo.
  Ejemplo OptiPMD:

  ```json
  {
    "AnalyzerType": "OptiPMD",
    "DataDictionary": {
      "AnalyzerSerialNumber": "1216",
      "SampleIdentifier": "IRAM 2 2024",
      "OperatorId": "Fer",
      "ProgramName": "ASTM D7345",
      "StartRunDate": "25 Apr 2026",
      "StartRunTime": "21:08",
      "IBP": "151.5",
      "FBP": "260.7",
      "Recovery": "98.1",
      "Residue": "1.3",
      "Recovered_0005": "167.0",
      "Recovered_0010": "174.0",
      "...": "..."
    }
  }
  ```

  Los valores son strings; los numéricos vienen sin formato fijo. Los puntos
  de la curva van como claves `Recovered_{pct:04}`.

#### Variante del OptiFuel

El OptiFuel usa los mismos puertos y la misma secuencia, con dos diferencias:

- **El JSON tiene otra forma.** En vez de `DataDictionary` trae `MetadataLst`
  (los datos del ensayo) y `DataLst` (una lista de resultados, cada uno con
  `Label`, `Unit` y `Value`):

  ```json
  {
    "AnalyzerType": "OptiFuel",
    "MetadataLst": {
      "InstrumentName": "...",
      "InstrumentSN": "...",
      "LimsID": "...",
      "SampleID": "...",
      "StartTime": "2026-11-20T12:11:40",
      "Operator": "...",
      "FuelType": "Gasoline"
    },
    "DataLst": [
      { "Label": "RON", "Unit": "", "Value": "89.0" },
      { "Label": "MON", "Unit": "", "Value": "83.4" },
      { "Label": "Benzene", "Unit": "%v", "Value": "0.04" }
    ]
  }
  ```

- **No manda el byte `0x00` final y deja la conexión abierta** hasta que le
  contestan. Por eso el colector no puede esperar el NUL ni el cierre.

Algunas unidades traen el signo de grado en la codificación de Windows
(un byte que no es UTF-8 válido). El colector lo lee igual.

#### Cómo sabe el colector que el mensaje terminó

Da el mensaje por completo con lo primero que pase:

1. llega el byte `0x00` (familia OptiPMD, OptiCPP, etc.);
2. se cierra la llave del objeto JSON que abrió el mensaje (así se recibe el
   OptiFuel, que no manda el `0x00`);
3. el equipo cierra la conexión;
4. pasa el tiempo de espera sin que llegue nada más (5 segundos de fábrica).

Un mensaje de más de 4 MB se rechaza. Si el equipo abre la conexión y no manda
nada (algunos lo hacen como prueba de vida), se cierra sin responder.

### 4. Respuesta del colector

- **Payload del colector → equipo**: JSON UTF-8 con dos campos:

  ```json
  {"Error":"","SaveCheckSum":"abcd1234"}
  ```

  - `Error`: string vacío `""` si el procesamiento fue OK, `"NACK"` si hubo
    error.
  - `SaveCheckSum`: hex checksum del payload guardado (usado por el equipo
    para confirmar persistencia downstream).

**Cuándo se responde.** El colector responde recién cuando terminó de procesar
el mensaje. `Error` va vacío solo si la muestra quedó guardada en la base de
datos (o si ya estaba guardada, porque el mensaje era repetido). Va `"NACK"` si
no se pudo guardar el mensaje original, si el plugin no lo pudo interpretar o si
no se pudo guardar la muestra; en ese caso el equipo conserva el resultado y lo
vuelve a mandar. Una falla al escribir el archivo para el LIMS no da `"NACK"`:
la muestra ya está guardada y la escritura se reintenta después.

Si por UDP llega algo que no es el beacon, el colector contesta `NAK`.

### 5. Cierre

Tras recibir la respuesta, el equipo cierra la conexión TCP (FIN). El ciclo
puede repetirse para múltiples ensayos.

## Implementación canónica

La implementación de referencia del **lado equipo** del protocolo vive en el
repositorio del colector como una herramienta CLI (`pac-mock`):

- `pac-mock lims send --target <ip> --json <file>`
- `pac-mock lab`: el laboratorio emulado, con un equipo de cada tipo manejado
  desde un panel web (ver `documentacion/ejecutable-pac-mock.md`).

Ese código ejecuta los 5 pasos anteriores y constituye la documentación
ejecutable del protocolo. Si este documento .md diverge del código de
`pac-mock`, el código es la fuente de verdad — este archivo se actualiza.

Adicionalmente, la implementación del **lado colector** (server LIMS) está
en `src/PacCollector.Infrastructure/Network/UdpServer.cs`, `TcpServer.cs` y
`MessageFraming.cs` (la regla para saber cuándo terminó el mensaje).

## Notas operativas

- No hay autenticación. La seguridad del canal depende del segmento de red
  del laboratorio (típicamente VLAN aislada para instrumentación).
- No hay cifrado. El JSON viaja en claro por TCP.
- Sin handshake de versión: si PAC modifica el wire format en una firmware
  update, el colector necesita actualización. El fallback "Print over
  Ethernet" (ver [print-ipp.md](./print-ipp.md)) mitiga este riesgo.
- El puerto TCP no está fijado por el protocolo; viaja en el ACK. El colector
  puede usar cualquier puerto disponible (9980 es el default por
  configuración, no por especificación).
