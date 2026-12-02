@echo off
chcp 65001 >nul
setlocal

rem ─── Сборка LastPick Checker ──────────────────────────────────────────────
rem Компилятор берём встроенный в Windows (.NET Framework 4.8) — SDK не нужен.

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [ОШИБКА] Не найден csc.exe. Нужен .NET Framework 4.x ^(есть в любой Windows 10/11^).
    exit /b 1
)

set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set OUT=build
if not exist "%OUT%" mkdir "%OUT%"

echo Компиляция...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /debug- /codepage:65001 ^
  /out:"%OUT%\LastPick-Checker.exe" ^
  /win32manifest:app.manifest ^
  /win32icon:icon.ico ^
  /r:"%FW%\System.dll" ^
  /r:"%FW%\System.Core.dll" ^
  /r:"%FW%\System.Drawing.dll" ^
  /r:"%FW%\System.Windows.Forms.dll" ^
  /r:"%FW%\System.Management.dll" ^
  /r:"%FW%\System.IO.Compression.dll" ^
  /r:"%FW%\System.IO.Compression.FileSystem.dll" ^
  src\*.cs src\Checks\*.cs

if errorlevel 1 (
    echo.
    echo [ОШИБКА] Сборка не удалась.
    exit /b 1
)

echo.
echo Готово: %OUT%\LastPick-Checker.exe
echo Запускать нужно от имени администратора ^(манифест попросит сам^).
endlocal
