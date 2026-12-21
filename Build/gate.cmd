@echo off
rem Type-checks the whole tree, then builds the installable package, and fails on whichever stage breaks.
rem Never runs ShaderCompiler: Build\ShadersCompiled holds the compiled shaders and build-mount.cmd stages them.
rem Usage: Build\gate.cmd [check | sbox folder]
rem
rem "check" runs the contracts and the type-check in a private object folder and takes no lock, so several lanes can
rem verify in parallel. The full run packages Build\mount and therefore takes the lock and the quiet tree: one run at
rem a time, because the stages share Build\obj.
rem
rem The lock is a directory holding run.pid, the process id of the gate that owns it, and run.started, its stamp in
rem the clock. A waiter asks Windows whether that pid still exists: a live owner is never cleared, whatever its age,
rem and a dead owner is cleared at once. Only a lock whose pid cannot be read or checked at all falls back to the
rem half-hour timeout, which is well past the longest stage.
setlocal
set "ROOT=%~dp0"
set "SBOX_PATH=%~1"
if /i "%~1"=="check" goto checkmode
if not defined SBOX_PATH set "SBOX_PATH=%FACEPUNCH_ENGINE%"
if not defined SBOX_PATH set "SBOX_PATH=C:\Program Files (x86)\Steam\steamapps\common\sbox"
for %%I in ("%SBOX_PATH%") do set "SBOX_PATH=%%~fI"
set "LOG=%TEMP%\citadel-gate-%RANDOM%-%RANDOM%.log"
set "LOCK=%TEMP%\citadel-gate.lock"

goto acquire

:checkmode
set "SBOX_PATH=%FACEPUNCH_ENGINE%"
if not defined SBOX_PATH set "SBOX_PATH=C:\Program Files (x86)\Steam\steamapps\common\sbox"
for %%I in ("%SBOX_PATH%") do set "SBOX_PATH=%%~fI"
set "PRIV=%ROOT%obj\check-%RANDOM%%RANDOM%"
dotnet run --project "%ROOT%Tools\Contracts\Contracts.csproj" -c Release "-p:SboxPath=%SBOX_PATH%" -- --root "%ROOT%.." --engine "%SBOX_PATH%"
if errorlevel 1 (
  echo contracts: failed
  exit /b 1
)
echo contracts: held
dotnet build "%ROOT%Check\deadlock.check.csproj" -c Release -nologo -v:m "-p:SboxPath=%SBOX_PATH%" "-p:BaseIntermediateOutputPath=%PRIV%\\" "-p:IntermediateOutputPath=%PRIV%\int\\" "-p:OutputPath=%PRIV%\out\\"
if errorlevel 1 (
  echo check: failed
  rmdir /s /q "%PRIV%" >nul 2>&1
  exit /b 1
)
echo check: held
rmdir /s /q "%PRIV%" >nul 2>&1
call :bind
if errorlevel 1 exit /b 1
exit /b 0

:acquire
setlocal EnableDelayedExpansion
set /a WAITED=0
set "ANNOUNCED="
set "OWNER="
where tasklist >nul 2>&1 && set "CAN_PROBE=1"
rem The owner is the cmd.exe running this script, reached by walking up from ids the shell does hand out; the parent
rem cmd.exe of a helper spawned for a one-liner is itself the helper's launcher, so the walk skips any cmd whose
rem command line is the one-liner.
del /q "%LOCK%.owner" >nul 2>&1
powershell -NoProfile -ExecutionPolicy Bypass -Command "$id=$PID; for($i=0;$i -lt 4;$i++){ $p=Get-CimInstance Win32_Process -Filter ('ProcessId=' + $id); if(-not $p){break}; $id=$p.ParentProcessId; $q=Get-CimInstance Win32_Process -Filter ('ProcessId=' + $id); if(-not $q){break}; if($q.Name -ne 'cmd.exe' -or $q.CommandLine -like '*powershell*'){continue}; Write-Output $q.ProcessId; break }" > "%LOCK%.owner" 2>nul
for /f "usebackq delims=" %%P in ("%LOCK%.owner") do set "OWNER=%%P"
del /q "%LOCK%.owner" >nul 2>&1

:wait
mkdir "%LOCK%" 2>nul
if not errorlevel 1 goto stamp

set "HOLDER="
set "STATE=none"
if exist "%LOCK%\run.started" set "STATE=unknown"
if exist "%LOCK%\run.pid" set /p HOLDER=<"%LOCK%\run.pid"
if defined HOLDER (
  set "STATE=unknown"
  if defined CAN_PROBE call :probe "!HOLDER!"
)
set "SAID="
if defined HOLDER set "SAID= as pid !HOLDER!"
if not defined ANNOUNCED (
  echo gate: another run holds %LOCK%!SAID!, waiting.
  set "ANNOUNCED=1"
)
if "!STATE!"=="dead" (
  call :steal "pid !HOLDER! is gone"
  goto wait
)
if not "!STATE!"=="live" (
  set /a WAITED+=1
  if "!STATE!"=="none" if !WAITED! GEQ 20 (
    call :steal "it holds no pid"
    goto wait
  )
  if !WAITED! GEQ 1800 (
    call :steal "it has held for half an hour and its pid cannot be checked"
    goto wait
  )
)
ping -n 2 127.0.0.1 >nul
goto wait

:stamp
if defined OWNER (
  > "%LOCK%\run.pid" echo !OWNER!
)
> "%LOCK%\run.started" echo !DATE! !TIME!
endlocal
goto acquired

:probe
rem Sets STATE to live for a pid Windows reports running and dead for one it does not; a pid that is not a number
rem leaves it unknown, which is what the half-hour fallback is for.
set "STATE=unknown"
set "P=%~1"
echo(!P!|findstr /r /c:"^[0-9][0-9]*$" >nul 2>&1 || goto :eof
set "STATE=dead"
for /f "tokens=2 delims=," %%A in ('tasklist /fi "PID eq !P!" /fo csv /nh 2^>nul') do if "%%~A"=="!P!" set "STATE=live"
goto :eof

:steal
rem Renaming first is what keeps two waiters from clearing one lock: only one rename of a given directory succeeds.
set "CLAIM=%LOCK%.stale-!RANDOM!!RANDOM!"
move "%LOCK%" "!CLAIM!" >nul 2>&1
if errorlevel 1 goto :eof
rmdir /s /q "!CLAIM!" >nul 2>&1
echo gate: cleared a dead lock: %~1.
set /a WAITED=0
goto :eof

:acquired

rem The source contracts of docs/regression-guards.md: parked state hands back, no physics body is disabled, no
rem engine member the installed engine lacks, no dropped file without a log line, every frame-hook override has its
rem subscriber marker, no game-object system is queried as a component, every harness case parses. The cases are
rem then bound against the package once it exists. Each failure is named by check.
dotnet run --project "%ROOT%Tools\Contracts\Contracts.csproj" -c Release "-p:SboxPath=%SBOX_PATH%" -- --root "%ROOT%.." --engine "%SBOX_PATH%"
if errorlevel 1 (
  echo contracts: failed
  goto fail
)
echo contracts: held

dotnet build "%ROOT%Check\deadlock.check.csproj" -c Release -nologo -v:m "-p:SboxPath=%SBOX_PATH%" > "%LOG%" 2>&1
set "CHECK_EXIT=%ERRORLEVEL%"
type "%LOG%"
set "CHECK_ERRORS="
for /f "tokens=1" %%E in ('findstr /c:" Error(s)" "%LOG%"') do if not defined CHECK_ERRORS set "CHECK_ERRORS=%%E"
if not defined CHECK_ERRORS set "CHECK_ERRORS=unknown"
if not "%CHECK_EXIT%"=="0" (
  if "%CHECK_ERRORS%"=="0" (
    echo check: failed
  ) else (
    echo check: failed, %CHECK_ERRORS% errors
  )
  del /q "%LOG%" >nul 2>&1
  goto fail
)
echo check: %CHECK_ERRORS% errors

call "%ROOT%build-mount.cmd" "%SBOX_PATH%" > "%LOG%" 2>&1
set "PACKAGE_EXIT=%ERRORLEVEL%"
type "%LOG%"
del /q "%LOG%" >nul 2>&1
if not "%PACKAGE_EXIT%"=="0" (
  echo package: failed
  goto fail
)
echo package: built
call :bind
set "BIND_EXIT=%ERRORLEVEL%"
rmdir /s /q "%LOCK%" >nul 2>&1
exit /b %BIND_EXIT%

:bind
rem The cases are bound against the assembly the package stage just wrote, which is the only time the mount and the
rem tree are known to agree. A run whose package is absent or older than the tree says so and passes.
dotnet run --project "%ROOT%Tools\Contracts\Contracts.csproj" -c Release "-p:SboxPath=%SBOX_PATH%" -- --root "%ROOT%.." --engine "%SBOX_PATH%" --bind
if errorlevel 1 (
  echo cases: failed
  exit /b 1
)
echo cases: held
exit /b 0

:fail
rmdir /s /q "%LOCK%" >nul 2>&1
exit /b 1
