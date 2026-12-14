@echo off
chcp 65001 >nul
cd /d "%~dp0"
if exist "src\SpiderRobot.Ui\bin\Debug\net8.0-windows\SpiderRobot.Ui.exe" (
    start "" "src\SpiderRobot.Ui\bin\Debug\net8.0-windows\SpiderRobot.Ui.exe"
) else (
    dotnet run --project src\SpiderRobot.Ui\SpiderRobot.Ui.csproj
)
