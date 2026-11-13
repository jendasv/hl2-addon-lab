@echo off
rem AddonLab - full build and checks: UI (lint, types, tests, build) + .NET (format, build, tests).
rem Usage: build.cmd [fast] [slow]   fast = skip npm ci and dotnet format; slow = also the upscaler parity tests (minutes)
setlocal
cd /d "%~dp0"
set "PATH=C:\Program Files\dotnet;%PATH%"
set FAST=%1

echo == UI
if /i not "%FAST%"=="fast" (
  call npm --prefix ui ci --no-audit --no-fund || goto :fail
)
call npm --prefix ui run lint || goto :fail
call npm --prefix ui run typecheck || goto :fail
call npm --prefix ui run test || goto :fail
call npm --prefix ui run build || goto :fail

echo == .NET
if /i not "%FAST%"=="fast" (
  dotnet format AddonLab.slnx --verify-no-changes || goto :fail
)
dotnet build AddonLab.slnx -c Release || goto :fail
rem slow upscaler parity (minutes per image) only on request: build.cmd slow
set TESTFILTER=--filter-not-trait "Category=Slow"
if /i "%1"=="slow" set TESTFILTER=
if /i "%2"=="slow" set TESTFILTER=
dotnet test --solution AddonLab.slnx -c Release --no-build -- %TESTFILTER% || goto :fail

echo.
echo BUILD OK
echo   GUI: src\AddonLab.App\bin\Release\net10.0-windows\AddonLab.exe
echo   CLI: src\AddonLab.Cli\bin\Release\net10.0-windows\al.exe
exit /b 0

:fail
echo.
echo BUILD FAILED
exit /b 1
