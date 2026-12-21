@echo off
setlocal
title Actualizar las herramientas de Brisa
echo Cierra Brisa antes de actualizar las herramientas.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0codigo\preparar.ps1"
if errorlevel 1 echo No se pudo completar la actualizacion. Revisa el mensaje de error.
pause
