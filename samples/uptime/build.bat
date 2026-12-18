@echo off
rem Builds the Uptime plugin into bin\ (Uptime.dll + plugin.json), ready to zip.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
call ..\..\sdk\build.bat || exit /b 1
cd /d "%~dp0"
if not exist bin mkdir bin
"%CSC%" /nologo /target:library /optimize+ /out:bin\Uptime.dll /r:..\..\sdk\bin\SysWidget.dll /r:System.Windows.Forms.dll Uptime.cs || exit /b 1
copy /y plugin.json bin\ >nul
