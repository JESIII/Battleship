@echo off
rem ------------------------------------------------------------
rem  Battleship - quick launcher
rem  Builds the C# game (Project2) and opens its launch menu.
rem ------------------------------------------------------------
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo The .NET SDK was not found on this computer.
    echo Install it from https://dotnet.microsoft.com/download and try again.
    pause
    exit /b 1
)

dotnet build Project2\BattleshipCS.csproj -v quiet --nologo
if errorlevel 1 (
    echo.
    echo Build failed - see the messages above.
    pause
    exit /b 1
)

start "" "Project2\bin\Debug\net10.0-windows\BattleshipCS.exe"