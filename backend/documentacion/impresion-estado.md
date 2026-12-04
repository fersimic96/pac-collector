# Recepción por impresión: qué está hecho

Estado al 27/11/2026. Esta tabla es la referencia de qué equipos y qué formas de
recibir están terminadas. Si se agrega o cambia algo, se actualiza acá y se
agrega su caso en el test.

## Cómo funciona

El equipo se configura para "imprimir" en la dirección de PAC Collector. El
programa recibe el informe por un solo puerto (`printPort`, 631 de fábrica) y
acepta dos formas, que distingue mirando los primeros bytes:

- **En crudo:** el equipo abre la conexión y manda el informe, sin esperar
  respuesta. El fin se detecta por las marcas de control o por silencio.
- **IPP:** el equipo manda el informe como un trabajo de impresión sobre HTTP y
  espera una respuesta. Se aceptan pedidos con largo declarado y en partes.

Después, el informe pasa por el plugin de impresión del equipo, que lo
reconoce por un texto del encabezado (`headerMarker`).

## Estado por equipo

"Probado con informe real" quiere decir que hay un informe sacado de un equipo
guardado como archivo de ejemplo, y un test que lo manda por una conexión de
verdad y comprueba que termina guardado como muestra. **Con el equipo conectado
a este programa se probó solo el OptiDist, el 27/11/2026.**

| Equipo | Forma de leer el informe | En crudo | IPP | Probado con equipo conectado |
|---|---|---|---|---|
| OptiFZP | etiqueta y valor | Probado con informe real | Probado con informe real | No |
| OptiCPP | etiqueta y valor | Probado con informe real | Probado con informe real | No |
| OptiPMD | tabla de destilación | Probado con informe real | Probado con informe real | No |
| OptiDist | informe del OptiDist | Probado con informe real | Probado con informe real | Sí (27/11/2026). Se lee incompleto: ver abajo |
| OptiFPP | — | Pendiente: no hay especificación | Pendiente | No |
| OptiMPP | — | Pendiente: no hay especificación | Pendiente | No |
| OptiMVD | — | Pendiente: no hay especificación | Pendiente | No |
| OptiFuel | — | Pendiente: no hay especificación | Pendiente | No |

Un informe de un equipo sin especificación no se pierde: queda guardado como
mensaje original, con el motivo "no print plugin matched".

## El informe del OptiDist

- **El encabezado pega modelo, serie y nombre:** `OptiDist 215003LB_706_OPTIDIST`
  es `OptiDist 2` (el modelo) + `15003` (la serie) + `LB_706_OPTIDIST`. La
  serie son los cinco dígitos que siguen al `2`; es la misma que informa el
  equipo cuando se le pregunta. Antes se leía `215003` y el mismo equipo
  figuraba dos veces. Un encabezado con otra cantidad de dígitos se rechaza:
  el informe queda guardado como mensaje original.
- **El tipo de equipo es `OptiDist`**, el mismo que por consulta (antes era
  `OptiDist2`).
- **Se lee incompleto:** identificación, IBP, residuo y recuperación. No lee
  el punto final (FBP) ni la curva. La muestra se guarda con el aviso "el
  ensayo es de destilación y llegó sin la curva ni el punto final (FBP)".
- **Si el mismo ensayo llega también por consulta**, no se duplica: si llegó
  primero el informe, el resultado por consulta completa esa misma muestra;
  si llegó primero el resultado, el informe se descarta como repetido. Falta
  comprobarlo con un ensayo real recibido por los dos caminos.

## Puertos

La recepción por impresión escucha en el puerto principal (`general.printPort`,
631 de fábrica) y en los **puertos adicionales** (`general.printExtraPorts`,
vacío de fábrica). Sirve para atender a la vez a equipos que imprimen a puertos
distintos: el OptiDist imprime al 9100.

- Todos los puertos entregan al mismo camino: no importa por cuál llegó un informe.
- Se abren todos o ninguno. Si uno está ocupado, la recepción no arranca y el
  error dice cuál es.
- Al guardar un cambio en los puertos, la recepción se reinicia sola.
- No se aceptan el puerto principal repetido, el de recepción por red, ni más
  de 8.
- **En Docker**, cada puerto tiene que estar además publicado en
  `docker-compose.yml`. El 9100 ya está, y entra al puerto principal: ahí no hace
  falta cargarlo como adicional.

## La dirección que usa el OptiDist

El OptiDist **no usa la dirección que le anuncia el colector** para sus informes
impresos: los manda a una dirección que tiene cargada a mano en su configuración.
Los dos OptiDist del laboratorio tienen `192.168.1.10` y `192.168.0.200`.

No es un error del programa. Para recibir sus informes impresos, la PC donde
corre PAC Collector tiene que tener una de esas direcciones, o hay que cambiar
la dirección de la impresora en el equipo. La consulta (el otro camino del
OptiDist) no tiene esta limitación: ahí es el programa el que llama al equipo.

## Dónde está cada cosa

| Qué | Dónde |
|---|---|
| Especificaciones | `src\PacCollector.Infrastructure\Plugins\Print\Specs\*.json` |
| Informes de ejemplo | `tests\PacCollector.Infrastructure.Tests\Fixtures\*_print_*.bin` |
| Test de punta a punta (las 8 combinaciones hechas) | `tests\PacCollector.Infrastructure.Tests\Network\PrintEndToEndTests.cs` |
| Test del resultado exacto de cada informe | `tests\PacCollector.ParityTests\PrintPluginParityTests.cs` |
| Recepción IPP: en partes, tamaño máximo, consultas de estado | `tests\PacCollector.Infrastructure.Tests\Network\NetworkAndProtocolTests.cs` |

## Límites conocidos

- **En crudo no hay respuesta al equipo.** Si el informe no se puede guardar, el
  equipo no se entera y no lo reenvía; el error queda en el registro. En IPP sí
  se le responde error.
- **Un solo lenguaje de impresora.** Los informes se leen quitando los códigos
  de control del lenguaje que usan estos equipos. Otro lenguaje no se entiende.
- **Solo se descartan las consultas IPP reconocidas** (datos de la impresora,
  lista de trabajos, validar, cancelar): se contestan y no se guardan. Todo lo
  demás se guarda como informe, incluido un cuerpo que no tenga encabezado IPP.
  Ante la duda no se descarta nada.

## Para agregar un equipo

1. Sacar un informe real del equipo y guardarlo como archivo de ejemplo.
2. Escribir su especificación (`pac-tool print spec test` ayuda a probarla).
3. Agregar la fila en esta tabla y el caso en `PrintEndToEndTests.cs`.
