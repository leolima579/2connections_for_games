@echo off
rem Builds "2Connections For Games.exe" with the C# compiler that ships with Windows.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /win32manifest:src\app.manifest /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:2Connections For Games.exe" src\*.cs
if errorlevel 1 (echo BUILD FAILED & pause & exit /b 1)
echo OK: "2Connections For Games.exe" built
