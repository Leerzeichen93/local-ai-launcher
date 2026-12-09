@echo off
rem Kompiliert den Modell-Starter. Einfach doppelklicken.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Compiler nicht gefunden: %CSC%
  pause
  exit /b 1
)
if not exist profile mkdir profile
if not exist logs mkdir logs
rem Laufende Programme sperren ihre .exe gegen Ueberschreiben, Umbenennen geht aber.
rem Darum die alten Dateien vorher beiseitelegen (*.exe.alt) und bei Fehlern zuruecklegen.
rem Laeuft eine alte Datei noch (z. B. websuche.exe in einer Claude-Code-Sitzung, die ein Update
rem ueberdauert hat), laesst sich auch *.exe.alt nicht loeschen: dann bekommt sie einen Zufallsnamen.
del /q *.exe.alt.* >nul 2>nul
for %%D in (ModellStarter websuche nachschlagewerk) do (
  if exist %%D.exe.alt del /q %%D.exe.alt >nul 2>nul
  if exist %%D.exe.alt ren %%D.exe.alt %%D.exe.alt.%RANDOM% >nul 2>nul
  if exist %%D.exe ren %%D.exe %%D.exe.alt >nul 2>nul
)
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:logo.ico /out:ModellStarter.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll src\*.cs
if errorlevel 1 (
  if not exist ModellStarter.exe if exist ModellStarter.exe.alt ren ModellStarter.exe.alt ModellStarter.exe
  echo.
  echo FEHLER beim Kompilieren. Bitte die Meldungen oben an Claude schicken.
  echo Haeufige Ursache: ModellStarter.exe ist noch geoeffnet. Im Task-Manager beenden, dann build.cmd noch einmal starten.
  pause
  exit /b 1
)
rem Kleiner Suchdienst fuer Claude Code (Websuche im Internet), eigene Konsolen-Datei
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /out:websuche.exe /r:System.dll /r:System.Web.Extensions.dll src\websuche\WebsucheServer.cs src\Websuche.cs
if errorlevel 1 (
  if not exist websuche.exe if exist websuche.exe.alt ren websuche.exe.alt websuche.exe
  echo.
  echo HINWEIS: websuche.exe konnte nicht gebaut werden. Laeuft Claude Code noch? Dann schliessen
  echo und build.cmd noch einmal starten. Der Starter selbst funktioniert trotzdem.
)
rem Nachschlagewerk fuer Claude Code (Suche in den eigenen PDFs), eigene Konsolen-Datei
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /out:nachschlagewerk.exe /r:System.dll /r:System.Web.Extensions.dll src\bibliothek\BibliothekServer.cs src\bibliothek\HtmlSeiten.cs src\Bibliothek.cs src\Sqlite.cs
if errorlevel 1 (
  if not exist nachschlagewerk.exe if exist nachschlagewerk.exe.alt ren nachschlagewerk.exe.alt nachschlagewerk.exe
  echo.
  echo HINWEIS: nachschlagewerk.exe konnte nicht gebaut werden. Laeuft Claude Code noch? Dann schliessen
  echo und build.cmd noch einmal starten. Der Starter selbst funktioniert trotzdem.
)
rem Lange Pfade (ueber 260 Zeichen) erlauben
if exist src\app.config (
  copy /y src\app.config ModellStarter.exe.config >nul
  copy /y src\app.config nachschlagewerk.exe.config >nul
)
rem alte Dateien wegraeumen (klappt nur, wenn sie nicht mehr laufen; sonst beim naechsten Mal)
for %%D in (ModellStarter websuche nachschlagewerk) do if exist %%D.exe if exist %%D.exe.alt del /q %%D.exe.alt >nul 2>nul
echo.
echo Fertig: ModellStarter.exe wurde erstellt.
pause
