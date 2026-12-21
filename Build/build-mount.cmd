@echo off
setlocal
set "SBOX_PATH=%~1"
if not defined SBOX_PATH set "SBOX_PATH=%FACEPUNCH_ENGINE%"
if not defined SBOX_PATH set "SBOX_PATH=C:\Program Files (x86)\Steam\steamapps\common\sbox"
for %%I in ("%SBOX_PATH%") do set "SBOX_PATH=%%~fI"

rem No ShaderCompiler run here, ever: the package ships the compiled shaders of the mount's own
rem shaders, staged below. None of Facepunch's ships - the general surfaces (pbr, environment layers,
rem overlay) are built by s&box's engine from the game's material data against the official s&box
rem Deadlock mount's compiled shaders when it is installed, and fall back to stock shaders when it isn't.
set "SHADER_ROOT=%~dp0obj\mount-shaders"
if not exist "%SHADER_ROOT%\shaders\" mkdir "%SHADER_ROOT%\shaders"
if not exist "%SHADER_ROOT%\shaders\" exit /b 1
copy /y "%~dp0..\Assets\shaders\deadlock_*.shader" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1
copy /y "%~dp0..\Assets\shaders\deadlock_*.hlsl" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1
rem The compiled outputs of the mount's own shaders, committed so a clean checkout builds without
rem a ShaderCompiler run. Regenerate them only with a compile on a machine that can afford one.
copy /y "%~dp0ShadersCompiled\*.shader_c" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1

rem The map picker's thumbnails, compiled from the PNGs beside this script: the engine finds a mount's
rem thumbnails by a hash of each scene's own path, so the PNGs alone are never read.
set "THUMB_ROOT=%~dp0obj\mount-thumbs"
if exist "%THUMB_ROOT%\" rmdir /s /q "%THUMB_ROOT%"
dotnet run --project "%~dp0Tools\Thumbs\Thumbs.csproj" -c Release -- compile "%~dp0MountPackage\thumbs" "%THUMB_ROOT%" citadel
if errorlevel 1 exit /b 1
rem The editor loads this project as a mount as well, and reads that mount's thumbnails from the project folder.
if not exist "%~dp0..\Mounts\citadel\thumbs\" mkdir "%~dp0..\Mounts\citadel\thumbs"
if not exist "%~dp0..\Mounts\citadel\thumbs\" exit /b 1
copy /y "%THUMB_ROOT%\*.vtex_c" "%~dp0..\Mounts\citadel\thumbs\" >nul
if errorlevel 1 exit /b 1

rem The assembly version has to say which tree the package came from: Build\Tools\Version hashes the package's
rem sources into Build\obj\mount-version.props, which deadlock.csproj imports. Nothing is stamped by hand, so an
rem unchanged tree rebuilds to the same version and any edit moves it.
dotnet run --project "%~dp0Tools\Version\Version.csproj" -c Release -- --root "%~dp0.." --out "%~dp0obj\mount-version.props"
if errorlevel 1 exit /b 1

dotnet build "%~dp0MountPackage\deadlock.csproj" -c Release -nologo "-p:SboxPath=%SBOX_PATH%" "-p:CompiledShaderDirectory=%SHADER_ROOT%\shaders" "-p:CompiledThumbnailDirectory=%THUMB_ROOT%"
if errorlevel 1 exit /b 1
if exist "%~dp0mount\citadel\deadlock.dll" del /q "%~dp0mount\citadel\deadlock.dll"
if exist "%~dp0mount\citadel\deadlock.dll" exit /b 1
if exist "%~dp0mount\citadel\deadlock.pdb" del /q "%~dp0mount\citadel\deadlock.pdb"
if exist "%~dp0mount\citadel\deadlock.pdb" exit /b 1
echo Built "%~dp0mount\citadel" - copy it into your s^&box mounts folder.
