@echo off
setlocal
call "%~dp0build.bat"
if errorlevel 1 exit /b 1

if not exist "%~dp0dist" mkdir "%~dp0dist"
if exist "%~dp0dist\WinToys-Portable" rmdir /s /q "%~dp0dist\WinToys-Portable"
mkdir "%~dp0dist\WinToys-Portable"

copy /y "%~dp0build\WinToys.exe" "%~dp0dist\WinToys-Portable\WinToys.exe" >nul
copy /y "%~dp0README.md" "%~dp0dist\WinToys-Portable\README.md" >nul

powershell -NoProfile -Command "Compress-Archive -Path '%~dp0dist\WinToys-Portable\*' -DestinationPath '%~dp0dist\WinToys-Portable.zip' -Force"
if errorlevel 1 (
  echo Package failed!
  exit /b 1
)
echo Package created: %~dp0dist\WinToys-Portable.zip
