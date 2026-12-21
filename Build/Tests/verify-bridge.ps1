# Check repeated bright and dark bands on the right side of the Midtown crossing.
# Use the fixed camera from midtown-view.csx. This is an image regression check,
# independent of the mount's material list and the average brightness of the frame.
param([Parameter(Mandatory)][string]$Image)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$bitmap = [System.Drawing.Bitmap]::new((Resolve-Path -LiteralPath $Image).Path)
try {
    if ($bitmap.Width -ne 960 -or $bitmap.Height -ne 540) {
        throw 'Expected a 960 by 540 crossing capture.'
    }
    $rows = foreach ($y in 349,351,353) {
        $edges = 0
        $last = 0
        for ($x = 660; $x -le 832; $x++) {
            # Look for the rising edge of each stripe. Skip adjacent samples of the same edge.
            # 25, not 65: with the winter snow on the crossing the stripe band measured 60 to 105 green over a
            # 30 to 40 pixel period in crosswalk-2026.12.19.1.png, so an 8 pixel rise tops out near 40. A frame
            # without the overlay is flat asphalt and shows no rise at 25 at all.
            $gain = [int]$bitmap.GetPixel($x,$y).G - [int]$bitmap.GetPixel(($x-8),$y).G
            if ($gain -ge 25 -and ($x-$last) -ge 20) {
                $last = $x
                $edges++
            }
        }
        $edges
    }
    $passed = @($rows | Where-Object { $_ -ge 3 }).Count -ge 2
    [pscustomobject]@{ Image = (Split-Path -Leaf $Image); RisingEdges = $rows; Passed = $passed }
    if (!$passed) { throw 'Crossing stripes missing. Check overlay loading before comparing lighting.' }
}
finally { $bitmap.Dispose() }
