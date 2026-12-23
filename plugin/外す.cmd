@echo off
rem 訓読文アドインをWordから外す。作った文書とフォントはそのまま残る
setlocal
set "DST=%~1"
if "%DST%"=="" set "DST=%LOCALAPPDATA%\KuntenWord"
set "ID={7E3B0C52-6D0A-4C35-9E1B-2F5A8D41C7A6}"
set "SYS=%SystemRoot%\System32"

"%SYS%\tasklist.exe" /fi "imagename eq WINWORD.EXE" 2>nul | "%SYS%\find.exe" /i "WINWORD.EXE" >nul
if not errorlevel 1 (
  echo Wordが開いています。文書を保存してWordを閉じてから、もう一度実行してください。
  if "%~1"=="" pause
  exit /b 1
)
if exist "%DST%\KuntenUninstall.exe" (
  echo exeで入れたものなので、外すための画面を開きます。
  start "" "%DST%\KuntenUninstall.exe"
  exit /b 0
)
"%SYS%\reg.exe" delete "HKCU\Software\Microsoft\Office\Word\Addins\KuntenWord.AddIn" /f >nul 2>nul
"%SYS%\reg.exe" delete "HKCU\Software\Classes\KuntenWord.AddIn" /f >nul 2>nul
for %%V in (64 32) do "%SYS%\reg.exe" delete "HKCU\Software\Classes\CLSID\%ID%" /f /reg:%%V >nul 2>nul
if exist "%DST%\KuntenWord.dll" del /q "%DST%\KuntenWord.dll"
if exist "%DST%\取説.pdf" del /q "%DST%\取説.pdf"
if exist "%DST%" rmdir "%DST%" 2>nul
echo 外しました。
if "%~1"=="" pause
exit /b 0
