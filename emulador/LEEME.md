# Emulador de equipos

Sirve para probar PAC Collector sin ir al laboratorio. Son equipos de mentira
que le hablan al programa igual que los reales: OptiDist, OptiFlash, OptiFuel,
OptiPMD, OptiCPP, OptiFZP, OptiFPP, OptiMPP y OptiMVD.

No toca el programa instalado ni sus datos. Trabaja contra una **copia de
prueba** del programa, con su propia base de datos.

## Encender

1. Abrir Docker Desktop.
2. Doble clic en `1-encender-emulador.bat`. La primera vez tarda unos minutos.
3. Se abren dos páginas:
   - `http://localhost:5185`: el **panel del emulador**.
   - `http://localhost:5184`: la **copia de prueba** del programa.

Los equipos emulados ya quedan cargados en la copia de prueba.

## Probar

En el panel del emulador:

- **Terminar ensayo** en un equipo: ese equipo termina un ensayo. A los pocos
  segundos la muestra aparece en la copia de prueba, y su archivo en la carpeta
  `emulador\salida`.
- **Repetir el último**: el equipo entrega otra vez el resultado de su último
  ensayo, sin cambiarle nada. El programa lo reconoce y no lo guarda de nuevo:
  en la pantalla Logs el mensaje figura como repetido y en Muestras sigue
  habiendo una sola. En el panel, la columna "Ensayos" pasa a `1 (+1 repetido)`.
- **Terminar un ensayo en TODOS los equipos**: lo mismo, en los 13 a la vez.
- **Apagar / Encender**: como desenchufar el equipo.
- En el OptiFlash, las **fallas simuladas** de la confirmación.

Ejemplo: apretar tres veces "Terminar ensayo" en el OptiFlash. La columna "En
espera" sube y vuelve a 0, y en "Pedidos del programa" se ve `resultado 3 /
confirmación 3`: el programa pidió cada resultado una vez y lo confirmó.

## Apagar

Doble clic en `2-apagar-emulador.bat`. Las muestras de prueba y los archivos de
`emulador\salida` quedan guardados para la próxima vez.

## Más detalle

`backend/documentacion/ejecutable-pac-mock.md`, sección "El laboratorio emulado".
