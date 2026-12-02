@echo off
chcp 65001 >nul
setlocal
rem Консольный прогон всех проверок без GUI — для отладки чеков.
rem Запускать из папки плагина: tools\selftest.bat

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319

if not exist build mkdir build

"%CSC%" /nologo /target:exe /platform:anycpu /codepage:65001 /main:LastPickChecker.SelfTest ^
  /out:build\selftest.exe ^
  /r:"%FW%\System.dll" /r:"%FW%\System.Core.dll" /r:"%FW%\System.Drawing.dll" ^
  /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\System.Management.dll" ^
  /r:"%FW%\System.IO.Compression.dll" /r:"%FW%\System.IO.Compression.FileSystem.dll" ^
  src\*.cs src\Checks\*.cs tools\SelfTest.cs

if errorlevel 1 exit /b 1

build\selftest.exe %*
endlocal
