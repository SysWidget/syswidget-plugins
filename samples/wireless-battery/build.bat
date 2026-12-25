@echo off
rem Builds the Wireless Battery plugin into bin\ (WirelessBattery.exe + plugin.json), ready to zip.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist bin mkdir bin
"%CSC%" /nologo /target:winexe /optimize+ /platform:x64 /out:bin\WirelessBattery.exe WirelessBattery.cs || exit /b 1
copy /y plugin.json bin\ >nul
