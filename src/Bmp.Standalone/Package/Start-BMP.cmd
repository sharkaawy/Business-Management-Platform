@echo off
setlocal
cd /d "%~dp0"
chcp 65001 >nul
if not exist bmp.settings.json (
  copy /y bmp.settings.example.json bmp.settings.json >nul
  echo.
  echo   First start: bmp.settings.json was created ^(SQL Server Express on this PC, database BMP_Demo^).
  echo   If BMP cannot connect, edit the "DefaultConnection" line in that file and start again - see README.txt.
)
echo.
echo   Starting BMP... the browser opens by itself. Close this window to stop.
echo.
Bmp.Standalone.exe
echo.
echo   BMP stopped. If that was not on purpose, the reason is printed above.
pause
