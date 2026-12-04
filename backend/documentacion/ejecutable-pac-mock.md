# Ejecutable — PacCollector.MockDevice (pac-mock)

Path: `src/PacCollector.MockDevice/`

Binario: `pac-mock`. Simulador de equipo PAC desde línea de comandos.
Implementa el **lado-equipo** de los dos protocolos para que se pueda
testear el colector sin hardware físico.

---

## Comandos

| Comando | Para qué |
|---|---|
| `pac-mock ipp send` | Manda un IPP print job al colector (modo Print). |
| `pac-mock lims send` | Hace el handshake LIMS Ethernet completo (UDP beacon + ACK + TCP JSON). |
| `pac-mock optidist serve` | Hace de un equipo por consulta con dos archivos fijos (estado y resultado). |
| `pac-mock lab` | **Laboratorio emulado**: un equipo de cada tipo, manejados desde un panel web. Ver la sección al final. |

---

## Tres usos

1. **Testing sin hardware**. Durante desarrollo o smoke tests no siempre hay
   un OptiPMD a mano. Con pac-mock se manda una fixture y se verifica que
   el colector reciba y procese todo.

2. **Spec ejecutable del protocolo**. El código de `pac-mock lims send` ES
   la implementación canónica del protocolo proprietary PAC. Si los docs
   markdown divergen del código, el código es la fuente de verdad. Esto
   blinda la documentación: cualquiera puede leer el código, entender
   exactamente qué hace el equipo, y reproducirlo.

3. **CI/CD y demos**. Smoke test end-to-end sin lab. En CI se levanta el
   Api en proceso, se invoca pac-mock para enviar fixtures, se verifica el
   output del hotfolder. Sin hardware. Sin red real.

---

## Program.cs
Path: `src/PacCollector.MockDevice/Program.cs`

Entry point. Dispatcher de subcomandos. Args a mano.

```
pac-mock <command> <subcommand> [options]
```

Comandos:
- `ipp send` → `IppCommand.RunAsync`.
- `lims send` → `LimsCommand.RunAsync`.
- `--help` / `-h` / `help` → muestra usage.

---

## IppCommand.cs
Path: `src/PacCollector.MockDevice/IppCommand.cs`

### `pac-mock ipp send --target HOST:PORT --payload FILE.bin`

Abre TCP al target, manda un POST IPP con el blob como body, lee la
respuesta del colector.

#### Args
- `--target` — destino, ej. `127.0.0.1:631`.
- `--payload` — path al `.bin` capturado.

#### Flujo
1. `File.ReadAllBytesAsync(payload)` → bytes.
2. `TcpClient.ConnectAsync(host, port)`.
3. Manda headers HTTP:
   ```
   POST /ipp HTTP/1.1
   Host: 127.0.0.1:631
   Content-Type: application/ipp
   Content-Length: <N>
   User-Agent: pac-mock/0.1
   Connection: close
   ```
4. Manda el body (los bytes del archivo).
5. `Shutdown(Send)` — cierra el lado write para que el server sepa que
   terminó el payload.
6. Lee la respuesta con timeout 5s.
7. Imprime preview de los primeros 200 bytes.

#### Exit codes
- `0` — OK (mandó y leyó respuesta, sin importar el contenido).
- `64` — Args inválidos.

---

## LimsCommand.cs
Path: `src/PacCollector.MockDevice/LimsCommand.cs`

### `pac-mock lims send --target HOST --json FILE [--udp-port 3000] [--timeout-ms 5000]`

Implementa el lado-equipo del **protocolo LIMS Ethernet completo**, paso
por paso.

#### Constantes
- `Beacon = [0x01, 0x02, 0x03]` (los 3 bytes mágicos del PAC).

#### Args
- `--target` — IP destino (típicamente la IP del colector).
- `--json` — path al archivo JSON con el payload del sample.
- `--udp-port` — puerto UDP destino del beacon (default 3000).
- `--timeout-ms` — timeout para ACK y respuesta TCP (default 5000).

#### Flujo (los 8 pasos)

1. **Bind UDP local en puerto efímero**:
   ```csharp
   using var udp = new UdpClient(0);  // puerto 0 = efímero asignado por OS
   ```

2. **Send beacon** UDP unicast al target:
   ```csharp
   await udp.SendAsync(Beacon, new IPEndPoint(targetAddr, opts.UdpPort));
   ```

3. **Espera ACK** en el UDP socket con timeout:
   ```csharp
   ackResult = await udp.ReceiveAsync(cts.Token);
   ```

4. **Parsea ACK** con regex `^ACK\s+(\S+)\s+(\d+)\s*$`:
   - Group 1 = IP del server.
   - Group 2 = puerto TCP.

5. **Abre TCP** al server:
   ```csharp
   await tcp.ConnectAsync(tcpHost, tcpPort);
   ```

6. **Manda payload**: bytes del JSON + byte `0x00` (NUL terminator).

7. **Lee respuesta** JSON con timeout. Espera algo como
   `{"Error":"","SaveCheckSum":"00A3"}`.

8. **Reporta** y devuelve exit code apropiado.

#### Exit codes
- `0` — Sample procesado, respuesta sin NACK.
- `3` — Timeout esperando ACK.
- `4` — ACK mal formado (no matchea el regex esperado).
- `5` — Respuesta del server contiene `NACK` (procesamiento falló downstream).
- `64` — Args inválidos.

#### Por qué importa que sea spec ejecutable

El protocolo PAC LIMS Ethernet no está documentado por el fabricante. Lo
inferimos por observación de tráfico de red. El doc markdown describe el
formato, pero **el código de LimsCommand.cs es la implementación canónica
del lado-equipo**. Si en algún momento hay duda sobre el formato exacto, el
orden, los timeouts o el manejo de errores, ese archivo es la fuente de
verdad.

---

## Ejemplos de uso

### Smoke test IPP con fixture OptiPMD

```bash
# Terminal A: levanto el colector (con print server enabled)
$ DataDir=/tmp/pac-test dotnet run --project src/PacCollector.Api -c Release

# Terminal B: mando el fixture
$ pac-mock ipp send \
    --target 127.0.0.1:6310 \
    --payload tests/PacCollector.ParityTests/Fixtures/optipmd_print_1216.bin

pac-mock ipp: connecting to 127.0.0.1:6310
pac-mock ipp: payload optipmd_print_1216.bin (40364 bytes)
pac-mock ipp: server response 655 bytes
pac-mock ipp: preview: HTTP/1.1 200 OK
Server: PAC-IRIS-CAPTURE/1.0
Content-Type: application/ipp
...

# Verifico el output
$ cat /tmp/pac-test/db/_global/master.csv
timestamp,serial,analyzerType,sampleId,operator,program,...
2026-06-01T...,1216,OptiPMD,IRAM 2 2024,Fer,ASTM D7345,...,151.5,260.7,1.3,98.1,...
```

### Smoke test LIMS con JSON real

```bash
$ pac-mock lims send \
    --target 127.0.0.1 \
    --json ../lims_json/raw_20260505_172011_140_169_254_69_30.json

pac-mock lims: payload raw_20260505_..._30.json (3873 bytes)
pac-mock lims: target 127.0.0.1:3000 (UDP beacon)
pac-mock lims: bound UDP local :56549
pac-mock lims: sent beacon [0x01 0x02 0x03] -> 127.0.0.1:3000
pac-mock lims: received 18 bytes from 127.0.0.1:3000: "ACK 127.0.0.1 9980"
pac-mock lims: parsed ACK -> TCP 127.0.0.1:9980
pac-mock lims: TCP connected
pac-mock lims: sent 3873B JSON + NUL
pac-mock lims: server response (34B): {"Error":"","SaveCheckSum":"005F"}
```

---

## Por qué no necesita System.CommandLine

Para 2 comandos chicos con 4-5 args cada uno, los args parseados a mano son
~30 líneas por comando. Agregar `System.CommandLine` (paquete beta) suma
una dependencia, complejidad de versionado, y no aporta nada que justifique
esos costos. `pac-mock` y `pac-tool` siguen el mismo patrón.

---

## El laboratorio emulado (`pac-mock lab`)

Hace de **todos los equipos a la vez**, para probar el programa sin ir al
laboratorio. Prende un equipo de cada tipo que el programa sabe recibir y los
deja andando. Desde un panel web se le pide a cada uno que termine un ensayo.

### Qué equipos trae

| Serie | Modelo (`model`) | Cómo entrega | Qué hace al terminar un ensayo |
|---|---|---|---|
| 90101 | `optidist` | Consulta, puerto 8825 | Deja el resultado en espera. Lo da por entregado cuando se lo piden (`Get Result`). |
| 90201 | `optiflash` | Consulta, puerto 8826 | Lo suma a su cola. Lo da por entregado cuando llega `Set ResultAck`. |
| 90301 | `optifuel` | Red (UDP 3000 + TCP 9980) | Manda el JSON `MetadataLst`/`DataLst`, sin el byte 00 final. |
| 90401 a 90406 | `optipmd`, `opticpp`, `optifzp`, `optifpp`, `optimpp`, `optimvd` | Red | Manda el JSON `DataDictionary` terminado en byte 00. |
| 90102 | `optidist-print` | Impresión en crudo (9100) | Imprime el informe del OptiDist. La serie tiene que tener 5 dígitos. |
| 90501 a 90503 | `optipmd-print`, `opticpp-print`, `optifzp-print` | Impresión IPP (631) | Imprime el informe por `POST /ipp`. |

Cada ensayo sale con una muestra nueva (`EMU041530-0001`, `-0002`...: día y hora
en que arrancó el emulador, y un número) y con la hora del momento. Por eso el
programa nunca la toma como repetida.

Los mensajes salen de **moldes**: mensajes reales de cada equipo, guardados en
`Templates/`, a los que se les cambian la serie, la muestra, el operador y las
horas. No llevan nombres de muestras ni de operadores del laboratorio (hay una
prueba que lo revisa).

### Cómo se usa

Con doble clic en `emulador\1-encender-emulador.bat` (ver `emulador/LEEME.md`).
Levanta dos cosas, separadas del programa instalado:

- una **copia de prueba** del programa, en `http://localhost:5184`;
- el **emulador**, con su panel en `http://localhost:5185`.

La copia de prueba tiene su propia base de datos y escribe en `emulador/salida`.
No comparte nada con el programa instalado.

En el panel, por cada equipo:

- **Terminar ensayo**: el equipo termina un ensayo. Se puede escribir el nombre
  de la muestra.
- **Repetir el último**: el equipo entrega otra vez el resultado de su último
  ensayo, igual byte por byte. Sirve para comprobar que el programa lo reconoce
  como repetido y no lo guarda de nuevo. Un equipo por red lo vuelve a mandar,
  uno por impresión vuelve a imprimir el informe y uno por consulta lo vuelve a
  ofrecer. El botón se habilita cuando el equipo ya terminó un ensayo. En un
  equipo por consulta no se puede repetir mientras quede un resultado en
  espera: el aviso del equipo no cambiaría y el programa no lo volvería a pedir.
- **Apagar / Encender**: como desenchufar el equipo. Un equipo por consulta
  apagado deja de contestar; el programa lo marca desconectado y lo vuelve a
  leer cuando se enciende.
- **Fallas simuladas** (solo OptiFlash): que ignore la confirmación, o que no
  la conteste.
- **Pedidos del programa**: cuántas veces el programa le pidió el estado, el
  resultado y la confirmación. Si aparece "DESCONOCIDOS", el programa mandó
  algo que no debía.

### Opciones

```
pac-mock lab [--collector HOST] [--config ARCHIVO.json] [--control-port 5185]
             [--setup-collector URL] [--emulator-ip IP] [--export-root /export]
             [--run-all] [--auto SEGUNDOS]
```

| Opción | Para qué |
|---|---|
| `--collector` | Dónde está el programa que se prueba. Por defecto `127.0.0.1`. |
| `--config` | Archivo JSON con la lista de equipos. Sin él, la tabla de arriba. |
| `--control-port` | Puerto del panel. `0` = sin panel. |
| `--setup-collector` | Dirección de la API del programa. Deja cargados en el programa todos los equipos emulados: los da de alta, les pone carpeta de salida, prende la consulta y la recepción de impresiones. **Solo para una copia de prueba**: cambia la configuración del programa. |
| `--emulator-ip` | Dirección del emulador vista desde el programa. Se averigua sola. |
| `--run-all` | Al arrancar, todos los equipos terminan un ensayo. |
| `--auto N` | Cada N segundos un equipo termina un ensayo, de a uno por vez. |

El panel también se maneja por HTTP, para usarlo desde un script:

```
curl http://localhost:5185/api/state
curl -X POST -d "" "http://localhost:5185/api/instruments/90201/run?sample=PRUEBA-1"
curl -X POST -d "" http://localhost:5185/api/run-all
curl -X POST -d "" "http://localhost:5185/api/instruments/90201/power?on=false"
curl -X POST -d "" "http://localhost:5185/api/instruments/90201/fault?ignoreAck=true"
```

### Lo que el emulador supone

Hay cosas de los equipos reales que todavía no se pudieron ver. El emulador las
resuelve así, y conviene tenerlo presente al leer una prueba:

- **Respuesta a `Set ResultAck`.** Se sabe que el OptiFlash contesta algo, pero
  no el texto exacto. El emulador contesta
  `<Response><command>Set</command><argument>ResultAck</argument></Response>`.
  El programa solo espera que llegue una respuesta completa.
- **Cola del OptiFlash.** El emulador entrega los resultados sin confirmar del
  más viejo al más nuevo, y en el estado muestra el último ensayo. En el equipo
  real se vio una vez que el estado mostraba un ensayo y `Get Result` entregaba
  otro anterior; el orden completo no está confirmado.
- **Dos resultados sin leer en el OptiDist.** El emulador los guarda y los
  entrega de a uno. No se sabe si el equipo real conserva los dos.
- **Formato del archivo de salida.** `--setup-collector` pone el formato para
  el LIMS a los equipos de destilación (OptiDist y OptiPMD) y CSV al resto,
  porque el formato para el LIMS solo escribe ensayos de destilación.

### Dónde está el código

| Qué | Dónde |
|---|---|
| El comando | `LabCommand.cs` |
| El laboratorio y su configuración | `Emulation/Lab.cs` |
| Equipos por consulta | `Emulation/PollInstrument.cs` |
| Equipos que envían por red | `Emulation/PushInstrument.cs` |
| Equipos que imprimen | `Emulation/PrintInstrument.cs` |
| El panel | `Emulation/ControlPanel.cs` |
| Configurar la copia de prueba | `Emulation/CollectorSetup.cs` |
| Los moldes | `Templates/` |
| Las pruebas contra el programa real | `tests/PacCollector.Infrastructure.Tests/Network/EmulatedLabTests.cs` |
