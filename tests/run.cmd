@echo off
rem Tests of the lab itself. It must pass good content, and catch every bug planted in BuggyMod.
setlocal
set "T=%~dp0.."
set FAILED=0
call "%T%\tmodlab.cmd" run "%T%\examples\scenarios\sample" --mod "%T%\examples\SampleMod" --check-expected --lab selftest || set FAILED=1
call "%T%\tmodlab.cmd" run "%T%\examples\scenarios\buggy" --mod "%T%\examples\BuggyMod" --check-expected --lab selftest || set FAILED=1
call "%T%\tmodlab.cmd" run "%T%\examples\scenarios\sample-multiplayer" --mod "%T%\examples\SampleMod" --check-expected --lab selftest || set FAILED=1
call "%T%\tmodlab.cmd" run "%T%\examples\scenarios\buggy-multiplayer" --mod "%T%\examples\BuggyMod" --check-expected --lab selftest || set FAILED=1
call "%T%\tmodlab.cmd" validate "%T%\tests\wrong.json" >nul 2>&1
if not errorlevel 64 echo The validator accepted wrong.json& set FAILED=1
call "%T%\tmodlab.cmd" validate "%T%\tests\wrong-multiplayer.json" >nul 2>&1
if not errorlevel 64 echo The validator accepted wrong-multiplayer.json& set FAILED=1
if %FAILED%==0 (echo ALL GOOD) else (echo SOMETHING FAILED)
exit /b %FAILED%
