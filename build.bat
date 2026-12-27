@echo off
chcp 65001 >nul
taskkill /f /im MediaVault.exe >nul 2>&1
if exist "FolderPanelControl.xaml" del /f /q "FolderPanelControl.xaml"
if exist "FolderPanelControl.xaml.cs" del /f /q "FolderPanelControl.xaml.cs"
echo Сборка MediaVault.exe...
dotnet publish MediaVault.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./dist
if %errorlevel% neq 0 (
    echo Ошибка сборки!
    pause
    exit /b %errorlevel%
)
echo Готово! Запуск...
start "" "dist\MediaVault.exe"
