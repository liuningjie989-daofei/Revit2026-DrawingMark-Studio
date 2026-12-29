@echo off
cd /d "%~dp0"
dotnet DeliverBIM.Trial.dll --workspace
if errorlevel 1 (
  echo Requires Microsoft .NET 8 Desktop Runtime x64 for Windows.
  pause
)
