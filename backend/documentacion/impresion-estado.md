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
verdad y comprueba que termina guardado como muestra. **Ninguna fila se probó
con el equipo conectado a este programa.**

| Equipo | Forma de leer el informe | En crudo | IPP | Probado con equipo conectado |
|---|---|---|---|---|
| OptiFZP | etiqueta y valor | Probado con informe real | Probado con informe real | No |
| OptiCPP | etiqueta y valor | Probado con informe real | Probado con informe real | No |
| OptiPMD | tabla de destilación | Probado con informe real | Probado con informe real | No |
| OptiDist2 | informe del OptiDist | Probado con informe real | Probado con informe real | No |
| OptiFPP | — | Pendiente: no hay especificación | Pendiente | No |
| OptiMPP | — | Pendiente: no hay especificación | Pendiente | No |
| OptiMVD | — | Pendiente: no hay especificación | Pendiente | No |
| OptiFuel | — | Pendiente: no hay especificación | Pendiente | No |

Un informe de un equipo sin especificación no se pierde: queda guardado como
mensaje original, con el motivo "no print plugin matched".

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
