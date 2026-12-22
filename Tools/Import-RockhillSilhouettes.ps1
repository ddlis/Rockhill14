# Repack the credited Redmoon torso and civilian RSI frames. Run with PowerShell 7 on Windows.
# No source file, equipment prototype, hand texture or armor sprite is modified.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Join-Path $PSScriptRoot '../Resources/Textures/Rockhill'
$human = Join-Path $root 'Mobs/Species/RedmoonHuman'
$clothes = Join-Path $root 'Clothing/Civilian/tunic-trousers.rsi'
$out = Join-Path $human 'silhouettes.rsi'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$states = [Collections.Generic.List[object]]::new()

# Preserve the neckline, sleeves, belt line, crotch seam, extremities and all attachment anchors.
# Only change the outer contour by one native pixel. Keep the opposite side of each profiling
# cut fixed: forward at the chest, backward at the seat, both at the belt.
function Copy-Contour([Drawing.Bitmap]$frame, [int]$y, [int]$left, [int]$right, [int]$delta) {
    if ($delta -eq 0) { return }
    foreach ($side in -1,1) {
        $edge = if ($side -lt 0) { $left } else { $right }
        if ($edge -lt 0) { continue }
        $color = $frame.GetPixel($edge, $y)
        if (!$color.A) { continue }
        if ($delta -gt 0) {
            $frame.SetPixel($edge + $side, $y, $color)
            $frame.SetPixel($edge, $y, $frame.GetPixel($edge - $side, $y))
        } else {
            $frame.SetPixel($edge - $side, $y, $color)
            $frame.SetPixel($edge, $y, [Drawing.Color]::FromArgb(0))
        }
    }
}

foreach ($sex in 'm','f') {
    $female = $sex -eq 'f'
    $name = if ($female) { 'female' } else { 'male' }
    foreach ($kind in 'torso','tunic') {
        $worn = $kind -eq 'tunic'
        $src = if ($worn) { Join-Path $clothes "equipped-$name-Human.png" } else { Join-Path $human "parts.rsi/torso_$sex.png" }
        $sheet = [Drawing.Bitmap]::new($src)
        try {
            if ($sheet.Width * $sheet.Height -ne 4096) { throw "Expected four 32x32 frames in $src" }
            $cols = $sheet.Width / 32
            foreach ($chest in 1..3) {
                foreach ($belt in 1..3) {
                    foreach ($hip in 1..3) {
                        if (!$female -and $chest -eq 2 -and $belt -eq 2 -and $hip -eq 2) { continue }
                        $id = "$kind-$sex-$chest$belt$hip"
                        $texture = [Drawing.Bitmap]::new(128,32)
                        try {
                            foreach ($dir in 0..3) {
                                $rect = [Drawing.Rectangle]::new(($dir % $cols)*32,[math]::Floor($dir/$cols)*32,32,32)
                                $frame = $sheet.Clone($rect, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
                                try {
                                    # The native Northern Human chest is an exact source frame, but its
                                    # side silhouette has a straight front edge. Smooth it by one native
                                    # pixel only, within the ordinary tunic profile, without moving any
                                    # sleeve/shoulder, waist, limb or attachment anchor. The unmodified
                                    # source pixels remain in parts.rsi and can still be used elsewhere.
                                    if ($female -and $dir -ge 2) {
                                        # The tunic already follows the original contour. Taper its two
                                        # outer ledge rows by one pixel to match the smooth neutral base.
                                        $rows = if ($worn) { 15,17 } else { 14..17 }
                                        $baselineDelta = if ($worn) { -1 } else { 1 }
                                        foreach ($y in $rows) {
                                            if ($dir -eq 2) {
                                                $front = 25
                                                while ($front -gt 16 -and !$frame.GetPixel($front,$y).A) { $front-- }
                                                Copy-Contour $frame $y -1 $front $baselineDelta
                                            } else {
                                                $front = 6
                                                while ($front -lt 15 -and !$frame.GetPixel($front,$y).A) { $front++ }
                                                Copy-Contour $frame $y $front -1 $baselineDelta
                                            }
                                        }
                                    }
                                    foreach ($y in 12..23) {
                                        $row = $y - [int]$female
                                        # Include the last side-facing chest row for female silhouettes
                                        # and tunic; otherwise the old width reappears abruptly there.
                                        $zone = if (($row -in 12..15) -or ($female -and $dir -ge 2 -and $row -eq 16)) { 0 } elseif ($row -in 17..18) { 1 } elseif ($row -in 19..21) { 2 } else { continue }
                                        $delta = @($chest,$belt,$hip)[$zone] - 2
                                        if (!$delta) { continue }
                                        # Only broaden the central profile rows, not entry/exit rows.
                                        # This avoids a two-pixel ledge at the edge of the shape.
                                        if ($female -and $dir -ge 2 -and $zone -eq 0 -and $delta -gt 0) {
                                            if ($worn -and $y -ne 15) { continue }
                                            if (!$worn -and $y -notin 15,16) { continue }
                                        }
                                        $left = 6
                                        $right = 25
                                        while ($left -lt 15 -and !$frame.GetPixel($left,$y).A) { $left++ }
                                        while ($right -gt 16 -and !$frame.GetPixel($right,$y).A) { $right-- }
                                        if ($dir -le 1 -and $worn -and $zone -eq 0) {
                                            # Preserve the arms. Move the side seams within the sleeve area.
                                            foreach ($edge in 11,19) {
                                                $side = if ($edge -eq 11) { -1 } else { 1 }
                                                $frame.SetPixel($edge,$y,$frame.GetPixel($edge-$side*$delta,$y))
                                            }
                                            continue
                                        }
                                        if ($dir -le 1 -and $worn -and $zone -eq 1) {
                                            $left = if ($female -and $row -eq 17) { 12 } else { 11 }
                                            $right = 30 - $left
                                        }
                                        if ($dir -ge 2) {
                                            if (($dir -eq 2 -and $zone -eq 0) -or ($dir -eq 3 -and $zone -eq 2)) { $left = -1 }
                                            if (($dir -eq 3 -and $zone -eq 0) -or ($dir -eq 2 -and $zone -eq 2)) { $right = -1 }
                                        }
                                        Copy-Contour $frame $y $left $right $delta
                                    }
                                    $g = [Drawing.Graphics]::FromImage($texture)
                                    try { $g.DrawImageUnscaled($frame,$dir*32,0) } finally { $g.Dispose() }
                                } finally { $frame.Dispose() }
                            }
                            $texture.Save((Join-Path $out "$id.png"),[Drawing.Imaging.ImageFormat]::Png)
                            $states.Add([ordered]@{name=$id;directions=4})
                        } finally { $texture.Dispose() }
                    }
                }
            }
        } finally { $sheet.Dispose() }
    }
}
[ordered]@{
    version = 1
    license = 'CC-BY-SA-3.0'
    copyright = 'Roguetown, Ratwood Keep and Redmoon Keep contributors. Rockhill contour adaptations. See ../SILHOUETTES.md for per-state sources.'
    size = @{x=32;y=32}
    states = $states
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'meta.json') -Encoding utf8NoBOM
Write-Output "$($states.Count) directional states."
