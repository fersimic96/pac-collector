# Equipos por consulta: la ficha

Hay equipos que no mandan solos sus resultados: hay que llamarlos y preguntarles.
Es la conexión **por consulta** (`poll`). El OptiDist y el OptiFlash trabajan así.

Los dos hablan igual: una conexión TCP (puerto 8825), un pedido en XML y una
respuesta en XML. Lo que cambia de uno a otro es la etiqueta que envuelve cada
mensaje y en qué campo viene cada dato.

Desde el 30/11/2026, lo propio de un equipo se puede escribir en una **ficha**:
un archivo JSON. Sumar un equipo que hable este protocolo es escribir su ficha;
no hace falta programar.

| Equipo | Cómo está hecho | Por qué |
|---|---|---|
| OptiDist | En código (`OptiDistProtocol.cs`) | Sus curvas vienen en un formato propio, que una ficha no describe |
| OptiFlash | Con ficha (`Network/Poll/Specs/optiflash.json`) | Su resultado es una lista plana de valores |

---

## Lo que una ficha no puede cambiar

Al equipo solo se le pueden mandar tres mensajes:

| Mensaje | Qué hace | Cuándo se manda |
|---|---|---|
| `Get PollStatus` | Pregunta el estado | Siempre, cada tanto |
| `Get Result` | Pide el resultado | Si el equipo avisa que hay uno y "Leer los resultados" está encendido |
| `Set ResultAck` | Confirma el resultado guardado | Solo si la ficha dice `"resultAck": true` y el equipo tiene encendido "Confirmar los resultados" |

Los arma el programa, siempre iguales. De la ficha solo sale la etiqueta que los
envuelve, y tiene que ser una sola palabra: una ficha no puede meter otro
pedido ni cambiar el texto de la confirmación. Además, al arrancar se comprueba
cada protocolo (`PollProtocols.EnsureKnownRequests`): uno que traiga otra cosa
(otro `Set`, otro argumento) se rechaza.

Las otras reglas de la consulta tampoco dependen de la ficha:

- **"Leer los resultados" viene apagado** en cada equipo. Con la lectura apagada
  el programa solo mira el estado.
- **"Confirmar los resultados" viene apagado** en cada equipo. Es lo único que
  el programa le manda a un equipo que no es una pregunta.
- **Si contesta otro número de serie, no se le pide nada más.**
- **Un resultado ya guardado no entra dos veces.**
- **Un resultado se pide una vez.** Mientras el aviso del equipo no cambie, no
  se le vuelve a pedir (ver "Equipos que hay que confirmar").

---

## Cómo es una ficha

```json
{
  "pluginId": "optiflash-poll-builtin",
  "displayName": "PAC OptiFlash (por consulta)",
  "analyzerType": "OptiFlash",

  "visualization": "scalar",
  "primaryKeys": ["CorrectedFlashPoint", "FlashPoint"],
  "primaryLabel": "Punto de inflamación",
  "primaryUnit": "°C",

  "poll": {
    "rootTag": "OptiFlash",
    "status": {
      "element": "PollStatus",
      "serialField": "achInstrumentSN",
      "statusTextField": "ProgressBar/description",
      "newDataField": "ulNewData",
      "newResultBit": 0,
      "resultMarkerFields": ["achSampleID", "tTimeAtEnd"]
    },
    "resultAck": true,
    "result": {
      "element": "Result",
      "serialField": "m_achInstrumentSN",
      "sampleIdField": "achSampleID",
      "operatorField": "achOperator",
      "programField": "Product/achStandardName",
      "startTimeField": "tTimeAtStart",
      "endTimeField": "tTimeAtEnd",
      "noDataValues": ["-2147483648"],
      "values": [
        { "key": "FlashPoint", "field": "lFlashPoint", "divideBy": 1000, "decimals": 1 },
        { "key": "FirePoint", "field": "lFirePoint", "divideBy": 1000, "decimals": 1, "omitIfZero": true },
        { "key": "AtmPressure", "field": "achAtmPressure" }
      ]
    }
  },

  "fieldSpecs": [
    { "key": "FlashPoint", "label": "Punto de inflamación medido", "unit": "°C", "group": "Resultado" }
  ]
}
```

| Parte | Qué dice |
|---|---|
| `rootTag` | La etiqueta que envuelve cada mensaje |
| `status.serialField` | Dónde viene el número de serie. Se compara con el del catálogo |
| `status.statusTextField` | Un texto que diga en qué está el equipo, para mostrar |
| `status.newDataField` y `newResultBit` | El número con el que el equipo avisa que tiene algo nuevo, y cuál de sus bits quiere decir "hay un resultado sin leer" (0 = el primero) |
| `status.resultMarkerFields` | Campos del estado que cambian cuando el equipo termina otro ensayo (la muestra, la hora de fin). Con el número de novedades forman la "firma" del aviso: mientras no cambie, no se vuelve a pedir el resultado |
| `resultAck` | `true` si el equipo sigue ofreciendo el mismo resultado hasta que se le confirma. Sin esto, al equipo nunca se le manda `Set ResultAck` |
| `result.*Field` | Dónde vienen la serie, la muestra, el operador, la norma y las horas |
| `result.noDataValues` | Lo que manda el equipo cuando no tiene un dato. Esos valores no se guardan |
| `values[]` | Cada dato del resultado: con qué nombre queda (`key`) y de qué campo sale (`field`) |
| `values[].divideBy` | El equipo manda enteros: `57000` con `divideBy` 1000 es 57,0. Sin `divideBy`, el dato va como texto |
| `values[].decimals` | Con cuántos decimales se escribe |
| `values[].omitIfZero` | Un 0 quiere decir "no se midió" y no se guarda |
| `primaryKeys` | El resultado principal: el primero de la lista que tenga valor |
| `fieldSpecs` | Cómo se llama cada dato para la persona, su unidad y su grupo |

Un campo dentro de una sección se escribe con `/`: `Product/achStandardName`.

Las horas son segundos desde el 1/1/1970 contados en el reloj del equipo, que
marca la hora local del laboratorio. Igual que en el OptiDist.

Las cuentas se hacen en decimal: 57000 / 1000 da 57 exacto.

Una ficha mal hecha no se carga, y dice por qué: falta el campo de la serie, la
etiqueta no es una sola palabra, un valor repetido, un `divideBy` en cero,
`primaryKeys` nombra un valor que no existe.

---

## El OptiFlash

La ficha se armó con los dos mensajes que entregó un OptiFlash PM arm real el
20/11/2026 (serie `100164`, firmware 5.26). Están guardados en
`resultados obtenidos\OptiFlash\` y son los que usan los tests.

Con el resultado real, la muestra queda así:

| Dato | Valor |
|---|---|
| Serie | `100164` |
| Muestra | `yt24 c` |
| Operador | `Paula` |
| Norma | `ASTM D93A` |
| Punto de inflamación medido | 57,0 °C |
| Punto de inflamación corregido | 60,0 °C |
| Punto de fuego | No se guarda: en ese ensayo no se midió |

### Lo que ya se sabe

| Qué | Cómo se supo |
|---|---|
| El primer bit de `ulNewData` avisa "hay un resultado". En el mensaje real vale 483 | Es lo que mira IRIS (plugin `Pac.OptiFlash` 3.1.0) |
| `Get Result` **no** hace que el equipo dé el resultado por entregado | Prueba del 3/12/2026: siguió ofreciendo la muestra `yt24 c` y el programa la pidió 1.257 veces |
| El equipo deja de ofrecerlo cuando recibe `Set ResultAck` | Es lo que manda IRIS después de guardar cada resultado |

### Lo que todavía no está comprobado con el equipo

Se ajusta en la ficha, sin programar.

| Duda | Qué se puso | Cómo se comprueba |
|---|---|---|
| Cuál de los dos puntos de inflamación se informa | Primero el corregido por presión | Preguntar al laboratorio |
| Que la confirmación funcione con el equipo real | El mensaje sale del plugin de IRIS. Probado solo con un equipo simulado | Con un ensayo de prueba, con "Confirmar los resultados" encendido |
| Si el equipo entrega un ensayo nuevo mientras el anterior sigue sin confirmar | Se cree que no: el 20/11 su estado mostraba la muestra `go10 14hs` y entregó `yt24 c` | Con dos ensayos de prueba |
| La hora del ensayo | Hora local, como en el OptiDist | Comparar con la pantalla del equipo |
| La dirección de red del equipo | — | El 20/11 estaba en `192.168.1.111`; el 27/11 en esa dirección contestó un OptiDist |

---

## Equipos que hay que confirmar

El OptiDist deja de avisar "tengo un resultado" cuando se lo piden. El OptiFlash
no: lo sigue ofreciendo hasta que recibe `Set ResultAck`. El conector
(`DevicePoller`) tiene dos reglas para eso.

**1. No repetir el pedido.** Un resultado se pide una vez. Si el equipo sigue
avisando lo mismo, no se le vuelve a pedir. "Lo mismo" es la firma del aviso:
el número de novedades y los campos de `resultMarkerFields`. En el OptiFlash,
`483|go10 14hs|1795186019`. Se vuelve a pedir cuando:

- la firma cambia (el equipo terminó otro ensayo), o
- el equipo dejó de avisar y volvió a avisar, o
- pasaron 5 minutos (`DevicePoller.DefaultSameResultRecheckMs`), por las dudas.

Esta regla vale siempre, con la confirmación encendida o apagada, y también si
el resultado no se pudo procesar.

**2. Confirmar.** Con "Confirmar los resultados" encendido en el equipo:

| Cómo quedó el resultado | ¿Se confirma? |
|---|---|
| Se guardó una muestra nueva | Sí |
| Ya estaba guardado (repetido) | Sí: así el equipo pasa al siguiente |
| No quedó ninguna muestra (equipo deshabilitado, mensaje no reconocido) | No |
| No se pudo procesar | No |

Después de confirmar se le vuelve a preguntar enseguida: si tiene otro resultado
en espera, lo entrega. Si lo que entrega es otra vez el que se acaba de
confirmar, se confirma una vez más y no se insiste hasta que su aviso cambie.
Si el equipo no contesta la confirmación, se corta la conexión, se vuelve a
conectar y la confirmación se reintenta la próxima vez que se pida el resultado.

**Qué cambia en el equipo.** Un resultado confirmado ya no le llega a otro
programa que lo esté esperando (IRIS). Por eso la opción viene apagada y se
enciende equipo por equipo, en la pantalla Equipos.

**Dónde se guarda la opción.** En la columna `poll_ack_results` de la tabla
`instruments`. Esa columna se agregó sin subir el número de versión de la base
(sigue en 4): la versión anterior del programa la ignora y puede seguir abriendo
la base.

---

## Dónde está cada cosa

| Qué | Dónde |
|---|---|
| El contrato de un protocolo de consulta | `Network/Poll/IPollProtocol.cs` |
| El protocolo armado desde una ficha | `Network/Poll/ConfigurablePollProtocol.cs` |
| La forma de una ficha | `Network/Poll/PollSpec.cs` |
| Cargar y revisar las fichas | `Network/Poll/PollSpecLoader.cs` |
| Las fichas que trae el programa | `Network/Poll/Specs/*.json` |
| El conector (lo común a todos) | `Network/Poll/PollConnector.cs`, `XmlPollClient.cs` |
| Los tests | `tests/PacCollector.Infrastructure.Tests/Network/OptiFlashPollTests.cs` |
| Los tests de "no repetir" y de la confirmación | `tests/PacCollector.Infrastructure.Tests/Network/PollResultAckTests.cs` |

Las fichas vienen dentro del programa. Para sumar un equipo se agrega su `.json`
en `Specs` y se vuelve a construir la imagen. Todavía no se pueden subir desde
la pantalla, como los plugins de red y de impresión.

## El simulador

Para probar la consulta sin el equipo está el **laboratorio emulado**
(`pac-mock lab`, ver `ejecutable-pac-mock.md`). Trae un OptiDist y un OptiFlash
que se comportan como los reales:

- el OptiDist deja de ofrecer el resultado cuando se lo piden;
- el OptiFlash guarda una cola de resultados y pasa al siguiente recién cuando
  le llega la confirmación (`Set ResultAck`). Se le pueden simular dos fallas:
  que ignore la confirmación o que no la conteste.

Cada equipo emulado cuenta los pedidos que recibe (estado, resultado,
confirmación y desconocidos). Con eso se comprueba que el programa pide cada
resultado una sola vez y que no manda nada fuera de los tres pedidos permitidos.

`pac-mock optidist serve` es el simulador anterior: contesta con los archivos
de estado y de resultado que se le pasan, cualquiera sea la etiqueta, y no
entiende la confirmación.

```
pac-mock optidist serve --status pollstatus.xml --result result.xml --host 0.0.0.0 --new-data
```
