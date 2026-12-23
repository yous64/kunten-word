@echo off
rem 訓読文アドインをWordに組み込む。管理者の権限は要らない。引数で置き場所を変えられる
setlocal
set "SRC=%~dp0"
set "DST=%~1"
if "%DST%"=="" set "DST=%LOCALAPPDATA%\KuntenWord"
set "ID={7E3B0C52-6D0A-4C35-9E1B-2F5A8D41C7A6}"
set "SYS=%SystemRoot%\System32"

"%SYS%\tasklist.exe" /fi "imagename eq WINWORD.EXE" 2>nul | "%SYS%\find.exe" /i "WINWORD.EXE" >nul
if not errorlevel 1 (
  echo Wordが開いています。文書を保存してWordを閉じてから、もう一度実行してください。
  goto fail
)
if not exist "%SRC%KuntenWord.dll" (
  echo KuntenWord.dll が見つかりません。ZIPを右クリックして「すべて展開」を選び、展開したフォルダーの中の 導入.cmd を実行してください。
  goto fail
)
if not exist "%DST%" mkdir "%DST%"
copy /y "%SRC%KuntenWord.dll" "%DST%\" >nul || goto copyfail
if exist "%SRC%取説.pdf" copy /y "%SRC%取説.pdf" "%DST%\" >nul

set "URL=file:///%DST:\=/%/KuntenWord.dll"
set "NAME=KuntenWord, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
for %%V in (64 32) do (
  call :class "HKCU\Software\Classes\CLSID\%ID%" %%V
)
"%SYS%\reg.exe" add "HKCU\Software\Classes\KuntenWord.AddIn" /ve /d "KuntenWord.AddIn" /f >nul || goto regfail
"%SYS%\reg.exe" add "HKCU\Software\Classes\KuntenWord.AddIn\CLSID" /ve /d "%ID%" /f >nul || goto regfail
set "KEY=HKCU\Software\Microsoft\Office\Word\Addins\KuntenWord.AddIn"
"%SYS%\reg.exe" add "%KEY%" /v FriendlyName /d "訓読文" /f >nul || goto regfail
"%SYS%\reg.exe" add "%KEY%" /v Description /d "白文と書き下し文の取り込み、返り点、縦書きの枠" /f >nul
"%SYS%\reg.exe" add "%KEY%" /v LoadBehavior /t REG_DWORD /d 3 /f >nul || goto regfail
echo 組み込みました。Wordを開くと「訓読文」タブが出ます。
echo 置き場所: %DST%
if "%~1"=="" pause
exit /b 0

:class
"%SYS%\reg.exe" add "%~1" /ve /d "KuntenWord.AddIn" /f /reg:%2 >nul 2>nul
"%SYS%\reg.exe" add "%~1\ProgId" /ve /d "KuntenWord.AddIn" /f /reg:%2 >nul 2>nul
"%SYS%\reg.exe" add "%~1\Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}" /f /reg:%2 >nul 2>nul
"%SYS%\reg.exe" add "%~1\InprocServer32" /ve /d "mscoree.dll" /f /reg:%2 >nul 2>nul
"%SYS%\reg.exe" add "%~1\InprocServer32" /v ThreadingModel /d "Both" /f /reg:%2 >nul 2>nul
for %%K in ("%~1\InprocServer32" "%~1\InprocServer32\1.0.0.0") do (
  "%SYS%\reg.exe" add %%K /v Class /d "Kunten.AddIn" /f /reg:%2 >nul 2>nul
  "%SYS%\reg.exe" add %%K /v Assembly /d "%NAME%" /f /reg:%2 >nul 2>nul
  "%SYS%\reg.exe" add %%K /v RuntimeVersion /d "v4.0.30319" /f /reg:%2 >nul 2>nul
  "%SYS%\reg.exe" add %%K /v CodeBase /d "%URL%" /f /reg:%2 >nul 2>nul
)
exit /b 0

:copyfail
echo ファイルを置けませんでした: %DST%
goto fail
:regfail
echo 登録できませんでした。学校や職場のPCでは、管理者が禁止していることがあります。
echo その場合も、フォントだけで使えます（取説の「アドインなしで使う」）。
:fail
if "%~1"=="" pause
exit /b 1
