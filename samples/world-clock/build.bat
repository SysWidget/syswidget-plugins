@echo off
rem Builds the World clock plugin into bin\ (WorldClock.exe + plugin.json), ready to zip.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist bin mkdir bin
"%CSC%" /nologo /target:exe /optimize+ /out:bin\WorldClock.exe /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll WorldClock.cs || exit /b 1
copy /y plugin.json bin\ >nul
