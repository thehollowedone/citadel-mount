# Package a tested build. Players only need the ZIP.
[CmdletBinding()]
param(
    [string] $MountPath,
    [string] $OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# $PSScriptRoot isn't set yet in a parameter's default, so the paths default here instead.
if (!$MountPath) { $MountPath = Join-Path $PSScriptRoot 'mount/citadel' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot 'mount' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
# The FileSystem assembly only forwards the zip types, so the assembly behind them has to be loaded too.
Add-Type -AssemblyName System.IO.Compression
$mount = (Resolve-Path -LiteralPath $MountPath).ProviderPath
$files = [ordered]@{}

function Add-MountFile([string] $Name, [string] $Source, [string] $Reference) {
    $file = Get-Item -LiteralPath $Source
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$file.Length) {
        throw "Invalid mount file $Name"
    }
    if ($Reference -and (Get-FileHash -LiteralPath $Source).Hash -ne (Get-FileHash -LiteralPath $Reference).Hash) {
        throw "The staged $Name differs from this checkout. Rebuild before packaging."
    }
    $files["mounts/citadel/$Name"] = $file.FullName
}

# Never archive an entire installation, the build tree or the Steam library.
$dll = 'package.local.deadlockmount.dll'
$assemblyPath = Join-Path $mount $dll
Add-MountFile $dll $assemblyPath
$assembly = [Reflection.AssemblyName]::GetAssemblyName($assemblyPath)
if ($assembly.Name -cne 'package.local.deadlockmount') { throw 'Unexpected mount assembly.' }
$version = $assembly.Version.ToString()
Add-MountFile 'README.txt' (Join-Path $PSScriptRoot 'INSTALL.txt')
foreach ($notice in 'Facepunch-LICENSE.txt','Esoterica-LICENSE.txt','meshoptimizer-LICENSE.txt') {
    Add-MountFile $notice (Join-Path $PSScriptRoot $notice)
}
Add-MountFile 'ThirdPartyNotices.txt' (Join-Path $mount 'ThirdPartyNotices.txt') (Join-Path $PSScriptRoot '../Code/Deadlock/Animation/ValveResourceFormat-LICENSE.txt')

$shaders = 'bloom','cosmic_veil','environment','glass','overlay','parallax_layered','particle','postprocess','smoke'
foreach ($shader in $shaders) {
    $source = "Assets/shaders/deadlock_$shader.shader"
    Add-MountFile $source (Join-Path $mount $source) (Join-Path $PSScriptRoot "../$source")
    Add-MountFile "${source}_c" (Join-Path $mount "${source}_c")
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot "../$source.meta")) {
        Add-MountFile "$source.meta" (Join-Path $mount "$source.meta") (Join-Path $PSScriptRoot "../$source.meta")
    }
}
foreach ($include in 'lighting','vertex','vertexinput') {
    $source = "Assets/shaders/deadlock_$include.hlsl"
    Add-MountFile $source (Join-Path $mount $source) (Join-Path $PSScriptRoot "../$source")
}

# The map picker's thumbnails: compiled from the PNGs again here, so a stale or hand-edited copy of one can't ship as
# the picker's art.
$thumbnailOutput = Join-Path $PSScriptRoot 'obj/thumbs-check'
if (Test-Path -LiteralPath $thumbnailOutput) { Remove-Item -LiteralPath $thumbnailOutput -Recurse -Force }
& dotnet run --project (Join-Path $PSScriptRoot 'Tools/Thumbs/Thumbs.csproj') -c Release -- compile (Join-Path $PSScriptRoot 'MountPackage/thumbs') $thumbnailOutput 'citadel'
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the map thumbnails.' }
$thumbnails = @(Get-ChildItem -LiteralPath $thumbnailOutput -Filter '*.vtex_c')
if (!$thumbnails.Count) { throw 'No map thumbnails were compiled.' }
foreach ($thumbnail in $thumbnails) {
    $name = "Mounts/citadel/thumbs/$($thumbnail.Name)"
    Add-MountFile $name (Join-Path $mount $name) $thumbnail.FullName
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($output)
$name = "citadel-mount-$version.zip"
$destination = Join-Path $output $name
$temporary = Join-Path $output ([IO.Path]::GetRandomFileName())
$archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
try {
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.Value, $entry.Key)
        }
    }
    finally { $archive.Dispose() }
    # Move fails if this version already exists. Never replace a published artifact.
    [IO.File]::Move($temporary, $destination)
}
finally {
    if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
}
Get-FileHash -Algorithm SHA256 -LiteralPath $destination
