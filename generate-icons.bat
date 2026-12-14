@echo off
setlocal
cd /d "%~dp0"

set "ASSETS_DIR=%~dp0Assets"

if "%~1"=="" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0generate-icons.ps1" -OutputDir "%ASSETS_DIR%"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0generate-icons.ps1" -ImagePath "%~1" -OutputDir "%ASSETS_DIR%"
)

if %errorlevel% neq 0 (
    echo.
    echo [ERROR] Icon generation failed.
)
echo.
pause
