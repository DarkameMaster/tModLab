@echo off
rem Builds the tool the first time (or when its source changes) and runs it.
setlocal
set "HERE=%~dp0"
dotnet build "%HERE%cli\tmodlab.csproj" -c Release -v q -nologo -clp:ErrorsOnly >"%TEMP%\tmodlab-build.log" 2>&1
if errorlevel 1 (
  type "%TEMP%\tmodlab-build.log" 1>&2
  exit /b 4
)
dotnet "%HERE%cli\bin\Release\net8.0\tmodlab.dll" %*
exit /b %errorlevel%
