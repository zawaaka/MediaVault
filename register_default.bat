@echo off
chcp 65001 >nul
set "EXE_PATH=%~dp0dist\MediaVault.exe"

if not exist "%EXE_PATH%" (
    echo Сначала запусти build.bat, чтобы собрать dist\MediaVault.exe!
    pause
    exit /b 1
)

echo Регистрация MediaVault в системе как приложения по умолчанию...

reg add "HKCU\Software\Classes\MediaVault.Media" /ve /d "Медиафайл MediaVault" /f >nul
reg add "HKCU\Software\Classes\MediaVault.Media\DefaultIcon" /ve /d "\"%EXE_PATH%\",0" /f >nul
reg add "HKCU\Software\Classes\MediaVault.Media\shell\open\command" /ve /d "\"%EXE_PATH%\" \"%%1\"" /f >nul

reg add "HKCU\Software\RegisteredApplications" /v "MediaVault" /t REG_SZ /d "Software\MediaVault\Capabilities" /f >nul
reg add "HKCU\Software\MediaVault\Capabilities" /v "ApplicationName" /t REG_SZ /d "MediaVault" /f >nul
reg add "HKCU\Software\MediaVault\Capabilities" /v "ApplicationDescription" /t REG_SZ /d "Быстрый локальный просмотрщик фото и видео" /f >nul

for %%E in (.mp4 .mkv .avi .mov .webm .wmv .flv .m4v .jpg .jpeg .png .gif .webp .bmp) do (
    reg add "HKCU\Software\MediaVault\Capabilities\FileAssociations" /v "%%E" /t REG_SZ /d "MediaVault.Media" /f >nul
    reg add "HKCU\Software\Classes\%%E\OpenWithProgids" /v "MediaVault.Media" /t REG_NONE /f >nul
)

echo.
echo Готово! MediaVault зарегистрирован в Windows.
echo Сейчас откроются параметры Windows — выбери MediaVault приложением по умолчанию для видео и фото.
start ms-settings:defaultapps
pause
