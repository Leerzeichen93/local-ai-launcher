@echo off
rem Installiert oder aktualisiert Mistral Vibe (Paket mistral-vibe) mit uv.
rem Einfach doppelklicken. Keine Administratorrechte noetig.
rem Quelle: https://docs.mistral.ai/vibe/code/cli/install-setup
setlocal
cd /d "%TEMP%"
set "PATH=%USERPROFILE%\.local\bin;%PATH%"
echo Mistral Vibe wird heruntergeladen und installiert. Das dauert ein bis zwei Minuten.
echo Laufende Vibe-Sitzungen bitte vorher beenden.
echo.
where uv >nul 2>nul
if not errorlevel 1 goto vibe
echo Zuerst kommt uv (Paketverwaltung fuer Python, offizieller Installer von Astral).
powershell -NoProfile -ExecutionPolicy ByPass -Command "irm https://astral.sh/uv/install.ps1 | iex"
where uv >nul 2>nul
if not errorlevel 1 goto vibe
echo.
echo uv liess sich nicht installieren. Bitte die Meldungen oben pruefen.
pause
exit /b 1

:vibe
uv tool install --upgrade --python 3.14 mistral-vibe
if errorlevel 1 (
  echo.
  echo Die Installation hat nicht geklappt. Bitte die Meldungen oben pruefen.
  pause
  exit /b 1
)
echo.
echo Fertig: Mistral Vibe ist installiert.
pause
exit /b 0
