@echo off
rem Preklad pbrtool.exe vestavenym prekladacem .NET Framework 4 (soucast Windows)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -optimize+ -platform:x64 -r:System.Drawing.dll -out:"%~dp0pbrtool.exe" "%~dp0pbrtool.cs"
