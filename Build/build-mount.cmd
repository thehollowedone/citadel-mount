@echo off
setlocal
set "SBOX_PATH=%~1"
if not defined SBOX_PATH set "SBOX_PATH=%FACEPUNCH_ENGINE%"
if not defined SBOX_PATH set "SBOX_PATH=C:\Program Files (x86)\Steam\steamapps\common\sbox"
for %%I in ("%SBOX_PATH%") do set "SBOX_PATH=%%~fI"

set "SHADER_COMPILER=%SBOX_PATH%\bin\managed\ShaderCompiler.exe"
if not exist "%SHADER_COMPILER%" (
    echo Could not find the s^&box shader compiler at "%SHADER_COMPILER%".
    echo Run build-mount.cmd with the path to your s^&box installation.
    exit /b 1
)

set "SHADER_ROOT=%~dp0obj\mount-shaders"
if not exist "%SHADER_ROOT%\shaders\" mkdir "%SHADER_ROOT%\shaders"
if not exist "%SHADER_ROOT%\shaders\" exit /b 1
copy /y "%~dp0..\Assets\shaders\deadlock_*.shader" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1
copy /y "%~dp0..\Assets\shaders\deadlock_*.hlsl" "%SHADER_ROOT%\shaders\" >nul
if errorlevel 1 exit /b 1

pushd "%SBOX_PATH%" || exit /b 1
"%SHADER_COMPILER%" -slang -assets "%SHADER_ROOT%"
set "SHADER_RESULT=%ERRORLEVEL%"
popd
if not "%SHADER_RESULT%"=="0" exit /b %SHADER_RESULT%

dotnet build "%~dp0MountPackage\deadlock.csproj" -c Release -nologo "-p:SboxPath=%SBOX_PATH%" "-p:CompiledShaderDirectory=%SHADER_ROOT%\shaders"
if errorlevel 1 exit /b 1
if exist "%~dp0mount\deadlock\deadlock.dll" del /q "%~dp0mount\deadlock\deadlock.dll"
if exist "%~dp0mount\deadlock\deadlock.dll" exit /b 1
if exist "%~dp0mount\deadlock\deadlock.pdb" del /q "%~dp0mount\deadlock\deadlock.pdb"
if exist "%~dp0mount\deadlock\deadlock.pdb" exit /b 1
echo Built "%~dp0mount\deadlock" - copy it into your s^&box mounts folder.
