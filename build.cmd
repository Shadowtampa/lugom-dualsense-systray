@echo off
rem Compila com o compilador C# que ja vem no Windows (.NET Framework 4). Nao precisa instalar nada.
cd /d "%~dp0"
if not exist bin mkdir bin
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /win32icon:docs\app.ico /out:bin\DualSenseBattery.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\DualSenseBattery.cs
