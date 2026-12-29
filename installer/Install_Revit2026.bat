@echo off
setlocal
cd /d "%~dp0"
set "DLL=..\src\DrawingMarkStudio\bin\Release\net8.0-windows\DeliverBIM.Team.dll"
set "TARGET=%APPDATA%\Autodesk\Revit\Addins\2026"
if not exist "%DLL%" (
  echo Run Build-Revit2026.cmd in the root folder first.
  goto failed
)
tasklist /FI "IMAGENAME eq Revit.exe" | findstr /I "Revit.exe" >nul && (
  echo Close Revit before installing.
  goto failed
)
if not exist "%TARGET%\DeliverBIM.Team" mkdir "%TARGET%\DeliverBIM.Team" || goto failed
copy /Y "%DLL%" "%TARGET%\DeliverBIM.Team\DeliverBIM.Team.dll" >nul || goto failed
if exist "%TARGET%\DeliverBIM.addin" del /F /Q "%TARGET%\DeliverBIM.addin"
if exist "%TARGET%\DrawingMarkStudio.addin" del /F /Q "%TARGET%\DrawingMarkStudio.addin"
copy /Y "DeliverBIM.addin" "%TARGET%\DeliverBIM.Team.addin" >nul || goto failed
echo Installed DeliverBIM V5.1.1 for the current user. Restart Revit 2026.
pause
exit /b 0
:failed
echo Installation did not complete.
pause
exit /b 1
