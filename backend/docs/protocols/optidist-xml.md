# OptiDist XML — protocolo de consulta por TCP 8825

## Propósito de este documento

Documentar el protocolo que usa IRIS (Enterprise / Workbench) para consultar
al OptiDist, y cómo lo implementa PAC Collector en modo **solo lectura**.

La información sale del análisis estático de `Pac.OptiDist.dll` (versión
3.1.3.21621) y de las pruebas con el equipo del laboratorio del 13 y 16 de
noviembre de 2026. El conector de PAC Collector se probó con los OptiDist
reales el 27 de noviembre y el 3 de diciembre de 2026.

El OptiFlash habla este mismo protocolo con otra etiqueta (`<OptiFlash>`) y
otros campos, y además se le puede confirmar cada resultado. Eso está en
`documentacion/consulta-por-ficha.md`.

## Especificación del protocolo

### Topología y roles

A diferencia de LIMS Ethernet, acá el **cliente es la PC** y el **equipo es el
servidor**:

- El OptiDist escucha en **TCP 8825**.
- La PC abre la conexión, envía un XML y recibe otro XML.
- La conversación queda abierta: se reutiliza para todas las consultas.
- El equipo atiende a **un solo cliente por vez**.

### Transporte

| Dato | Valor |
|---|---|
| Transporte | TCP |
| Puerto del equipo | 8825 (de fábrica) |
| Formato | XML UTF-8, sin compresión ni cifrado |
| Checksum | No tiene |
| Fin de mensaje | La etiqueta `</OptiDist>` |
| Byte cero | No se usa |
| Autenticación | No tiene |
| Descubrimiento | IRIS usa UDP 8824; PAC Collector usa la IP configurada |

### Secuencia

```
┌──────────────┐                                  ┌──────────────┐
│ PC / colector│                                  │   OptiDist   │
│              │ ─── TCP connect :8825 ─────────► │              │
│              │ ─── Get PollStatus (143 B) ────► │              │
│              │ ◄─── PollStatus XML (≈1126 B) ── │              │
│              │                                  │              │
│              │      ... cada 1 segundo ...      │              │
│              │                                  │              │
│              │ ─── Get PollStatus ────────────► │              │
│              │ ◄─── PollStatus con ulNewData=1 ─ │              │
│              │ ─── Get Result (139 B) ────────► │              │
│              │ ◄─── Result XML (≈16 KB) ─────── │              │
│              │ ─── Get PollStatus ────────────► │              │
│              │ ◄─── PollStatus con ulNewData=0 ─ │              │
└──────────────┘                                  └──────────────┘
```

Regla de oro: **primero se pregunta el estado y solo se pide el resultado si
el bit 0 de `ulNewData` está en 1**. Si se pide el resultado sin que haya uno
pendiente, el equipo corta la conversación sin contestar.

Segunda regla: **un resultado se pide una sola vez.** El colector recuerda con
qué aviso pidió el último resultado (el valor de `ulNewData` y el número de
muestra). Si el equipo sigue avisando lo mismo, no lo vuelve a pedir: es el que
ya se pidió. Lo vuelve a pedir cuando el aviso cambia o, por las dudas, cada 5
minutos. El OptiDist deja de ofrecer el resultado apenas lo entrega, así que con
él esta regla casi no actúa; existe por el OptiFlash, que lo sigue ofreciendo
hasta que se le confirma.

### 1. Pedido de estado

Texto exacto, 143 bytes en UTF-8:

```xml
<?xml version="1.0" encoding="UTF-8"?><OptiDist version="1"><Request><command>Get</command><argument>PollStatus</argument></Request></OptiDist>
```

Sin saltos de línea ni espacios entre etiquetas.

### 2. Pedido de resultado

Texto exacto, 139 bytes en UTF-8:

```xml
<?xml version="1.0" encoding="UTF-8"?><OptiDist version="1"><Request><command>Get</command><argument>Result</argument></Request></OptiDist>
```

Es idéntico al anterior salvo `PollStatus` → `Result`.

### 3. Respuesta de estado

```xml
<?xml version="1.0" encoding="utf-8"?><OptiDist version="1">
<Response><command>Get</command><argument>PollStatus</argument></Response>
<PollStatus>
  <achSerialNumber>15003</achSerialNumber>
  <achInstrumentName>15003</achInstrumentName>
  <achProtocolVersion>1.0</achProtocolVersion>
  <nDistillationStatus>0</nDistillationStatus>
  <achDistillationStatus> </achDistillationStatus>
  <lactVolume>10467</lactVolume>
  <lChargeVolume>100000</lChargeVolume>
  <lDistRate>0</lDistRate>
  <ulTestRunCriteria>160727</ulTestRunCriteria>
  <nBasePlateId>0</nBasePlateId>
  <achBasePlate>50</achBasePlate>
  <lVaporTmpC>29490</lVaporTmpC>
  <lSampleTmpC>-2147483648</lSampleTmpC>
  <lHeaterTmpC>33668</lHeaterTmpC>
  <lCondenserTmpC>40002</lCondenserTmpC>
  <lReceiverTmpC>29655</lReceiverTmpC>
  <lAmbientTmpC>33969</lAmbientTmpC>
  <lAirPressure>891</lAirPressure>
  <achSampleNo />
  <achNotes />
  <achOperator>SUPERTEC S.A.</achOperator>
  <achProductName>CC 0818 81.60</achProductName>
  <nTempUnit>0</nTempUnit>
  <nPressureUnit>2</nPressureUnit>
  <nDistTime>2222</nDistTime>
  <ulNewData>0</ulNewData>
  <nAlarmId>0</nAlarmId>
  <nMsgId>0</nMsgId>
  <ulAnalyserModi>0</ulAnalyserModi>
</PollStatus></OptiDist>
```

Campos principales:

| Campo | Tipo | Significado |
|---|---|---|
| `achSerialNumber` | texto | Número de serie del equipo |
| `achInstrumentName` | texto | Nombre del equipo |
| `achProtocolVersion` | texto | Versión del protocolo (1.0) |
| `nDistillationStatus` | entero | Etapa del ensayo (0 = listo, 4/5 = destilando, etc.) |
| `achDistillationStatus` | texto | Texto de la etapa |
| `lactVolume` | entero ×0.01 | Volumen recuperado |
| `lChargeVolume` | entero ×0.01 | Volumen cargado |
| `lDistRate` | entero ×0.001 | Velocidad de destilación |
| `lVaporTmpC` | entero ×0.001 | Temperatura de vapor |
| `lSampleTmpC` | entero ×0.001 | Temperatura de muestra |
| `lHeaterTmpC` | entero ×0.001 | Temperatura del calefactor |
| `lCondenserTmpC` | entero ×0.001 | Temperatura del condensador |
| `lReceiverTmpC` | entero ×0.001 | Temperatura del receptor |
| `lAmbientTmpC` | entero ×0.001 | Temperatura ambiente |
| `lAirPressure` | entero | Presión atmosférica (según `nPressureUnit`) |
| `achSampleNo` | texto | Muestra en curso |
| `achOperator` | texto | Operador |
| `achProductName` | texto | Producto |
| `nTempUnit` | entero | 0 = °C, 1 = °F |
| `nPressureUnit` | entero | 0 = Pa, 1 = hPa, 2 = kPa, 3 = mbar, 4 = Bar, 5 = mmHg, 6 = psi, 7 = Torr |
| `nDistTime` | entero | Tiempo de ensayo en segundos |
| **`ulNewData`** | entero | **Bitmask de datos nuevos** |
| `nAlarmId` | entero | Alarma activa (0 = sin alarma) |
| `nMsgId` | entero | Mensaje |

#### Bitmask `ulNewData`

| Bit | Bandera | Significado |
|---|---|---|
| 0 | `ResultAvailable` | Hay un resultado para pedir con `Get Result` |
| 1 | `ProductAvailable` | Producto nuevo |
| 2 | `StandardAvailable` | Norma nueva |
| 3 | `Compound1078Available` | Compuesto 1078 nuevo |
| 4 | `Compound850Available` | Compuesto 850 nuevo |
| 5 | `ReportAvailable` | Informe nuevo |
| 6 | `CalibrationAvailable` | Calibración nueva |

PAC Collector solo usa el bit 0. Los demás se muestran en el log si aparecen.

### 4. Respuesta de resultado

Es un XML de aproximadamente 16–19 KB con estas secciones:

| Sección | Contenido |
|---|---|
| `CommonResultData` | Datos generales y resultados principales |
| `DistData` | Curvas de destilación |
| `FBPData` | Curvas del punto final |
| `SpecPointResults` | Puntos de especificación |
| `Product` | Configuración del producto |
| `Standard` | Norma |
| `Compound` / `Compound1078` / `Compound850` | Compuesto |
| `Report` | Configuración del informe, incluida la salida a LIMS |

Campos principales de `CommonResultData`:

| Campo | Escala | Significado |
|---|---|---|
| `chSerialNumber` | — | Serie |
| `chInstrumentName` | — | Nombre del equipo |
| `chSampleNo` | — | Muestra |
| `chOperator` | — | Operador |
| `chNotes` | — | Notas |
| `tTimeAtStart` | Unix | Inicio del ensayo |
| `tTimeAtEnd` | Unix | Fin del ensayo |
| `lEndType` | — | Tipo de finalización (5, 6 y 7 = anormal) |
| `lRecovery` | ×0.001 | Recuperado (%) |
| `lResidu` | ×0.001 | Residuo (%) |
| `lLoss` | ×0.001 | Pérdida (%) |
| `lFBPVapTemp` | ×0.001 | Temperatura del punto final (°C) |
| `lFBPVolume` | ×0.001 | Volumen al punto final |
| `nTestDuration` | — | Duración en segundos |

Curvas de `DistData`:

| Campo | Escala | Contenido |
|---|---|---|
| `alVapTemp_bin` | hex ×0.001 | Temperatura de vapor observada, 101 puntos |
| `allVapTempAdjusted_bin` | hex ×0.001 | Temperatura ajustada |
| `alVapTempCorrected_bin` | hex ×0.001 | Temperatura corregida por presión |
| `alVapTempEvaporated_bin` | hex ×0.001 | Temperatura evaporada |
| `anDistTime_bin` | hex | Tiempo por punto |
| `anDistRate_bin` | hex ×0.1 | Velocidad |
| `anLiqTemp_bin` | hex ×0.1 | Temperatura de líquido |
| `anHeatTemp_bin` | hex ×0.1 | Temperatura del calefactor |
| `lResultIBPobsv` | ×0.001 | IBP observado |
| `lResultIBPcorr` | ×0.001 | IBP corregido |
| `lResultFBPcorr` | ×0.001 | FBP corregido |

Formato de las listas: valores hexadecimales separados por `;`, por ejemplo
`1971E;19802;...`. El valor `1971E` es `104222`, que dividido por 1000 da
104,222 °C.

Valores "sin dato":

| Valor | Significado |
|---|---|
| `-2147483648` | Sin dato (int) |
| `2147483648` / `80000000` hex | Sin dato (curvas) |
| `-32768` / `32768` / `8000` hex | Sin dato (short/curvas) |

PAC Collector los convierte en `null` y descarta esos puntos de la curva.

## Implementación en PAC Collector

| Componente | Archivo |
|---|---|
| Modelos y lectura de los XML del OptiDist | `src/PacCollector.Infrastructure/Network/Poll/OptiDistModels.cs` y `OptiDistProtocol.cs` |
| Lo propio del OptiDist para el conector (etiqueta, pedidos, serie, aviso de resultado) | `src/PacCollector.Infrastructure/Network/Poll/OptiDistPollProtocol.cs` |
| Contrato de un protocolo de consulta y lista de los que trae el programa | `src/PacCollector.Infrastructure/Network/Poll/IPollProtocol.cs` |
| Cliente TCP, para cualquier equipo | `src/PacCollector.Infrastructure/Network/Poll/XmlPollClient.cs` |
| Conector y bucle de consulta, para cualquier equipo | `src/PacCollector.Infrastructure/Network/Poll/PollConnector.cs` (`PollConnector` y `DevicePoller`) |
| Del resultado a la muestra | `src/PacCollector.Infrastructure/Network/Poll/OptiDistResultInterpreter.cs` |
| Arranque y parada | `POST /api/poll-listener/start` y `/stop`; opción `general.pollEnabled` |
| Equipos a consultar | El catálogo: equipos con conexión "Consulta" (`PUT /api/instruments/{serie}`) |
| Simulador | `src/PacCollector.MockDevice/OptiDistCommand.cs` |

Para sumar otro equipo que hable este mismo protocolo con otra etiqueta se escribe
una clase como `OptiDistPollProtocol` y se la agrega a `PollProtocols.Builtin`. El
conector no se toca. Un protocolo que traiga un pedido que no sea `Get PollStatus`
o `Get Result` se rechaza al arrancar.

### Configuración

Los equipos a consultar no están en `settings.json`: son los equipos del
**catálogo** (pantalla Equipos) que tienen la conexión "Consulta". Se cargan
desde la pantalla o con `PUT /api/instruments/{serie}`:

```json
{
  "analyzerType": "OptiDist",
  "connection": "poll",
  "ip": "192.168.1.20",
  "pollPort": 8825,
  "pollIntervalMs": 1000,
  "pollReadResults": false
}
```

| Campo del equipo | De fábrica | Descripción |
|---|---|---|
| `connection` | — | `poll` para que se lo consulte |
| `ip` | — | IP del equipo |
| `pollPort` | 8825 | Puerto TCP del equipo |
| `pollIntervalMs` | 1000 | Intervalo entre consultas, en milisegundos (de 200 a 60000) |
| `pollReadResults` | `false` | Si es false, **nunca** pide `Get Result`; solo consulta el estado |
| `pollAckResults` | `false` | Solo para equipos que esperan confirmación (el OptiFlash). Con el OptiDist no se usa |

La serie con la que se carga el equipo tiene que ser la que el equipo informa
en su estado. Si en esa dirección contesta otra serie, no se le pide nada más.

Lo que vale para todos los equipos está en `settings.json`, en `general`:

| Campo | De fábrica | Descripción |
|---|---|---|
| `pollEnabled` | `false` | Habilita la consulta |
| `pollConnectTimeoutMs` | 5000 | Tiempo máximo para conectar |
| `pollReceiveTimeoutMs` | 15000 | Tiempo máximo para leer cada XML |
| `pollReconnectDelayMs` | 10000 | Espera entre reconexiones |

**Para la primera prueba con un equipo**, dejar `pollReadResults` en `false`.
Así el programa solo pregunta el estado y no retira resultados del equipo.
Cuando esté validado, ponerlo en `true`.

### API

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/api/server/status` | Incluye `pollRunning`, `pollError` y `pollDevices`: un registro por equipo consultado (conectado, último error, si tiene un resultado pendiente) |
| POST | `/api/poll-listener/start` | Arranca la consulta a los equipos del catálogo con conexión por consulta |
| POST | `/api/poll-listener/stop` | La detiene |
| PUT | `/api/instruments/{serie}` | Carga o cambia un equipo del catálogo |

Ejemplo:

```powershell
Invoke-RestMethod http://127.0.0.1:5174/api/server/status
Invoke-RestMethod -Method Post http://127.0.0.1:5174/api/poll-listener/stop
Invoke-RestMethod -Method Post http://127.0.0.1:5174/api/poll-listener/start
```

### Simulador

El proyecto `pac-mock` implementa el lado equipo:

```powershell
pac-mock optidist serve `
  --status tests/PacCollector.Infrastructure.Tests/Fixtures/optidist-status.xml `
  --result tests/PacCollector.Infrastructure.Tests/Fixtures/optidist-result.xml `
  --port 18825 `
  --new-data
```

- `--new-data`: el primer `PollStatus` anuncia `ulNewData=1`; después de
  entregar el resultado vuelve a 0.
- `--once`: atiende una sola conexión y sale.
- Por defecto escucha en `127.0.0.1:8825`.

Con el simulador se puede probar toda la cadena sin tocar el equipo real:

```powershell
# 1. levantar el simulador
pac-mock optidist serve --status ... --result ... --port 18825 --new-data

# 2. cargar el equipo en el catálogo con conexión "poll", ip 127.0.0.1 y pollPort 18825
# 3. arrancar la API y consultar /api/server/status
```

Para probar con varios equipos a la vez está el laboratorio emulado
(`pac-mock lab`), que trae un OptiDist y un OptiFlash por consulta manejados
desde un panel web. Ver `documentacion/ejecutable-pac-mock.md`.

## Seguridad y convivencia con IRIS

- **Solo lectura.** Al OptiDist, PAC Collector solo le manda `Get PollStatus` y
  `Get Result`. No envía `Set ClaimedByClient` ni ningún otro comando `Set`.
  La única excepción en todo el programa es `Set ResultAck`, que se le manda
  solo al OptiFlash, solo si ese equipo tiene encendida la opción "confirmar los
  resultados" y solo después de guardar la muestra.
- **Un solo cliente por equipo.** IRIS deja la conversación abierta. Mientras
  Workbench esté conectado a un OptiDist, ese equipo no le contesta a PAC
  Collector. Hay que elegir uno de los dos para cada equipo.
- **No pedir resultado si el bit 0 está en 0.** El equipo corta la
  conversación.
- **No usar `pollReadResults: true` en la primera prueba.** Primero validar el
  estado; después habilitar resultados.
- **No probar en un equipo en medio de un ensayo.**
- **Revisar la licencia/EULA de IRIS** antes de usar esto en producción.
  Este código es una implementación propia del protocolo, no código de PAC.

## Tiempos medidos y defaults

| Parámetro | IRIS | PAC Collector |
|---|---|---|
| Conexión TCP | Sin timeout explícito (default del sistema) | 5 s |
| Envío | `SendTimeout = 2000` ms | 2 s (implícito) |
| Lectura | **15 s efectivos** (el código pasa 45 s pero `XMLStreamReader` los ignora) | 15 s |
| Polling | 1 s (parámetro `PollStatusInterval`, 1–12 s) | 1 s (configurable de 0,2 a 60 s) |
| Reconexión | 10 s (`ReconnectionPeriod` en `OptiDist.ini`) | 10 s (configurable) |

## Diferencias con IRIS

| Aspecto | IRIS | PAC Collector |
|---|---|---|
| Descubrimiento | UDP 8824 + `ClaimedByClient` | IP configurada; sin claim |
| Comandos | Lee y escribe (`Set`, `TestStart`, `SendAll*`, etc.) | Solo `Get PollStatus` y `Get Result` (más `Set ResultAck`, solo al OptiFlash) |
| Persistencia | SQL Server de Enterprise | Base SQLite de PAC Collector (`paccollector.db`): el XML original y la muestra. Además, el archivo para el LIMS |
| Log de comunicación | `OptiDistCommunication.log` (si `CommLog=1`) | Registro del programa (pantalla Logs y carpeta `logs`) y el XML original guardado en la base |
| Convivencia | Ocupa el equipo mientras está abierto | Requiere que IRIS esté cerrado para ese equipo |

## Pendientes

| # | Pendiente |
|---|---|
| 1 | Mapeo exhaustivo de todos los campos del resultado a `Sample.Extra` (hoy se guardan los escalares; las curvas van a `Curve` y al XML crudo) |
| 2 | Descubrimiento UDP 8824 para no depender de la IP configurada |
| 3 | Comandos de escritura (`TestStart`, `SendAll*`) si algún día se decide controlar el equipo |
