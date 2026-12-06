@echo off
rem Installiert Claude Code mit dem offiziellen Installer von Anthropic.
rem Einfach doppelklicken. Keine Administratorrechte noetig.
rem Quelle: https://code.claude.com/docs/en/setup
setlocal
cd /d "%TEMP%"
echo Claude Code wird heruntergeladen und installiert. Das dauert ein bis zwei Minuten,
echo waehrenddessen ist keine Fortschrittsanzeige zu sehen.
echo.
curl -fsSL https://claude.ai/install.cmd -o claude-install.cmd
if errorlevel 1 (
  echo Download fehlgeschlagen. Bitte Internetverbindung pruefen.
  pause
  exit /b 1
)
call claude-install.cmd
del claude-install.cmd
echo.
if exist "%USERPROFILE%\.local\bin\claude.exe" (
  echo Fertig: Claude Code ist installiert unter %USERPROFILE%\.local\bin\claude.exe
) else (
  echo claude.exe wurde nicht am ueblichen Ort gefunden. Bitte die Meldungen oben pruefen.
)
pause
