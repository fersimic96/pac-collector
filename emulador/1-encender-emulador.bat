@echo off
rem Enciende el emulador de equipos y una COPIA DE PRUEBA de PAC Collector.
rem No toca el programa instalado ni sus datos.
cd /d "%~dp0.."
echo.
echo  Encendiendo el emulador y la copia de prueba del programa...
echo  (la primera vez tarda unos minutos)
echo.
docker compose -f docker-compose.emulador.yml up -d --build
if errorlevel 1 (
  echo.
  echo  NO SE PUDO ENCENDER. Revisar que Docker Desktop este abierto.
  pause
  exit /b 1
)
echo.
echo  Esperando a que arranque...
timeout /t 10 /nobreak >nul
start "" http://localhost:5185
start "" http://localhost:5184
echo.
echo  Listo.
echo    Panel del emulador:            http://localhost:5185
echo    Copia de prueba del programa:  http://localhost:5184
echo    Archivos que escribe la copia: carpeta emulador\salida
echo.
pause
