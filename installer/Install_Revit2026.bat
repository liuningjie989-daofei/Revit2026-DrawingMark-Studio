@echo off
chcp 65001 >nul
set "TARGET=%APPDATA%\Autodesk\Revit\Addins\2026"
echo 正在安装「出图标记助手 (DrawingMarkStudio)」到 Revit 2026...
if not exist "%TARGET%\DrawingMarkStudio" mkdir "%TARGET%\DrawingMarkStudio"
copy /Y "%~dp0DrawingMarkStudio.addin" "%TARGET%\DrawingMarkStudio.addin" >nul
copy /Y "%~dp0DrawingMarkStudio\DrawingMarkStudio.dll" "%TARGET%\DrawingMarkStudio\DrawingMarkStudio.dll" >nul
echo.
echo 安装完成！请重启 Revit 2026，在顶部「出图标记」选项卡中使用。
pause
