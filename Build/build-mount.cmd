@echo off
setlocal
set "SBOX_PATH=%~1"
if not defined SBOX_PATH set "SBOX_PATH=%FACEPUNCH_ENGINE%"
if not defined SBOX_PATH set "SBOX_PATH=C:\Program Files (x86)\Steam\steamapps\common\sbox"
for %%I in ("%SBOX_PATH%") do set "SBOX_PATH=%%~fI"

rem No ShaderCompiler run here, ever: the package ships the nine compiled shaders of the mount's own
rem shaders, staged below. Nothing of Facepunch's ships: the general surfaces (pbr, environment layers,
rem overlay) are built by s&box's engine straight from the game's material data against the official
rem s&box Deadlock mount's compiled shaders when that mount is installed, and fall back to s&box's
rem stock shaders when it isn't.
set "SHADER_ROOT=%~dp0obj\mount-shaders"
if not exist "%SHADER_ROOT%\shaders\" mkdir "%SHADER_ROOT%\shaders"
if not exist "%SHADER_ROOT%\shaders\" exit /b 1
copy /y "%~dp0..\Assets\shaders\deadlock_*.shader" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1
copy /y "%~dp0..\Assets\shaders\deadlock_*.hlsl" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1
rem The nine compiled outputs of the mount's own shaders, committed so a clean checkout builds without
rem a ShaderCompiler run. Regenerate them only with a compile on a machine that can afford one.
copy /y "%~dp0ShadersCompiled\*.shader_c" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1

dotnet build "%~dp0MountPackage\deadlock.csproj" -c Release -nologo "-p:SboxPath=%SBOX_PATH%" "-p:CompiledShaderDirectory=%SHADER_ROOT%\shaders"
if errorlevel 1 exit /b 1
if exist "%~dp0mount\citadel\deadlock.dll" del /q "%~dp0mount\citadel\deadlock.dll"
if exist "%~dp0mount\citadel\deadlock.dll" exit /b 1
if exist "%~dp0mount\citadel\deadlock.pdb" del /q "%~dp0mount\citadel\deadlock.pdb"
if exist "%~dp0mount\citadel\deadlock.pdb" exit /b 1
echo Built "%~dp0mount\citadel" - copy it into your s^&box mounts folder.
