# Package a tested build. Players only need the ZIP.
[CmdletBinding()]
param(
    [string] $MountPath = (Join-Path $PSScriptRoot 'mount/deadlock'),
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'mount')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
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
    $files["mounts/deadlock/$Name"] = $file.FullName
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

$shaders = 'bloom','cosmic_veil','environment','glass','overlay','parallax_layered','particle','pbr','postprocess','smoke'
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
