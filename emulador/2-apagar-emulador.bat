@echo off
rem Apaga el emulador y la copia de prueba del programa.
rem Las muestras de prueba y los archivos de emulador\salida quedan guardados.
cd /d "%~dp0.."
docker compose -f docker-compose.emulador.yml down
echo.
echo  Emulador apagado.
pause
