# Deadlock's pbr.vfx is ported as one body behind several FEATURES blocks: deadlock_pbr.shader and
# deadlock_pbr_translucent.shader for the props, deadlock_hero.shader and its three class halves for the toon surfaces.
# s&box reads VS and PS from the .shader file itself, not through an include, so the body is in every one and this keeps
# the copies honest. Called by the mount's build before anything is packaged.

$shaders = Join-Path $PSScriptRoot '..\Assets\shaders'
$marker = 'struct VertexInput'

# The halves were added with LF endings to files checked out with CRLF; compare the text, not the bytes.
function Get-Body( [string] $path ) {
    $text = (Get-Content -Raw $path) -replace "`r`n", "`n"
    $at = $text.IndexOf($marker)

    if ($at -lt 0) {
        Write-Error "$([System.IO.Path]::GetFileName($path)) must carry the body from '$marker' down."
        exit 1
    }

    return $text.Substring($at)
}

$body = Get-Body (Join-Path $shaders 'deadlock_pbr.shader')

foreach ($half in Get-ChildItem -Path $shaders -Filter 'deadlock_*.shader' -File | Where-Object { $_.Name -like 'deadlock_pbr*.shader' -or $_.Name -like 'deadlock_hero*.shader' }) {
    if ((Get-Body $half.FullName) -ne $body) {
        Write-Error "$($half.Name) differs from deadlock_pbr.shader below the FEATURES block. Edit every half."
        exit 1
    }
}

exit 0
