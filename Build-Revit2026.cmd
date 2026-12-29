@echo off
setlocal
cd /d "%~dp0"
dotnet --list-sdks | findstr /R "^[89]\. ^1[0-9]\." >nul || (
  echo Install the Microsoft .NET 8 SDK x64 for Windows. Desktop Runtime alone cannot build the plugin.
  goto failed
)
dotnet run --project tests\MidpChecks -c Release || goto failed
dotnet build src\DrawingMarkStudio\DrawingMarkStudio.csproj -c Release || goto failed
echo Build passed. To install for this user close Revit and run installer\Install_Revit2026.bat.
pause
exit /b 0
:failed
echo Build failed. No plugin was installed.
pause
exit /b 1
