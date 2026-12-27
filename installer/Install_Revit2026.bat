@echo off
chcp 65001 >nul
set "ADDIN_DIR=%APPDATA%\Autodesk\Revit\Addins\2026"
set "TARGET_DIR=%ADDIN_DIR%\DrawingMarkStudio"

echo ==================================================
echo   DeliverBIM (Revit 2026) 一键安装程序
echo ==================================================
echo 目标目录: %ADDIN_DIR%

if not exist "%TARGET_DIR%" mkdir "%TARGET_DIR%"

if exist "%ADDIN_DIR%\DrawingMarkStudio.addin" (
    del /f /q "%ADDIN_DIR%\DrawingMarkStudio.addin" >nul 2>&1
)

copy /Y "%~dp0DeliverBIM.addin" "%ADDIN_DIR%\DeliverBIM.addin" >nul
copy /Y "%~dp0DrawingMarkStudio\DrawingMarkStudio.dll" "%TARGET_DIR%\DrawingMarkStudio.dll" >nul

if %errorlevel% neq 0 (
    echo.
    echo [安装失败] 请先关闭 Revit 2026 后重试！
    pause
    exit /b 1
)

echo.
echo [安装成功] 请重启 Revit 2026，在顶部功能区点击「DeliverBIM」标签页即可使用。
pause
