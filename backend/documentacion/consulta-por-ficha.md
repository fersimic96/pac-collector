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

Al equipo solo se le mandan dos pedidos: `Get PollStatus` y `Get Result`. Los
arma el programa, siempre iguales. De la ficha solo sale la etiqueta que los
envuelve, y tiene que ser una sola palabra: una ficha no puede meter otro
pedido. Además, al arrancar se comprueba cada protocolo
(`PollProtocols.EnsureReadOnly`).

Las otras reglas de la consulta tampoco dependen de la ficha:

- **"Leer los resultados" viene apagado** en cada equipo. Con la lectura apagada
  el programa solo mira el estado.
- **Si contesta otro número de serie, no se le pide nada más.**
- **Un resultado ya guardado no entra dos veces.**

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
      "newResultBit": 0
    },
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

### Lo que todavía no está comprobado con el equipo

Se ajusta en la ficha, sin programar.

| Duda | Qué se puso | Cómo se comprueba |
|---|---|---|
| Qué bit de `ulNewData` avisa "hay un resultado" | El primero, como en el OptiDist. En el mensaje real vale 483 | Anotar el valor sin resultados nuevos y después de un ensayo de prueba |
| Cuál de los dos puntos de inflamación se informa | Primero el corregido por presión | Preguntar al laboratorio |
| Si `Get Result` hace que el equipo dé el resultado por entregado | No se sabe. Por eso la lectura viene apagada | Con un ensayo de prueba |
| La hora del ensayo | Hora local, como en el OptiDist | Comparar con la pantalla del equipo |
| La dirección de red del equipo | — | El 20/11 estaba en `192.168.1.111`; el 27/11 en esa dirección contestó un OptiDist |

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

Las fichas vienen dentro del programa. Para sumar un equipo se agrega su `.json`
en `Specs` y se vuelve a construir la imagen. Todavía no se pueden subir desde
la pantalla, como los plugins de red y de impresión.

## El simulador

`pac-mock optidist serve` sirve también para un OptiFlash: contesta con los
archivos de estado y de resultado que se le pasan, cualquiera sea la etiqueta.

```
pac-mock optidist serve --status pollstatus.xml --result result.xml --host 0.0.0.0 --new-data
```
