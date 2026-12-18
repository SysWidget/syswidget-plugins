@echo off
rem Builds bin\SysWidget.dll from SysWidget.Plugins.cs: the plugin API for compiling DLL plugins.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist bin mkdir bin
"%CSC%" /nologo /target:library /optimize+ /out:bin\SysWidget.dll SysWidget.Plugins.cs || exit /b 1
