# Requires a checked-out/pinned copy of the source chooser, accessory definitions and DMI.
# Run from the Rockhill checkout with PowerShell 7. Source inputs, license and paths: the generated RSI's attribution.
param(
    [Parameter(Mandatory = $true)][string]$SourceDirectory,
    [string]$OutputRoot = (Get-Location).Path
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Location).Path
$utf = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Drawing

function Open-Dmi([string]$file) {
    $bytes = [IO.File]::ReadAllBytes($file)
    $description = $null
    for ($p = 8; $p -lt $bytes.Length;) {
        $length = $bytes[$p] * 16777216 + $bytes[$p + 1] * 65536 + $bytes[$p + 2] * 256 + $bytes[$p + 3]
        $chunk = [Text.Encoding]::ASCII.GetString($bytes, $p + 4, 4)
        if ($chunk -in @('zTXt', 'tEXt')) {
            $begin = $p + 8
            $end = [Array]::IndexOf($bytes, [byte]0, $begin)
            if ([Text.Encoding]::ASCII.GetString($bytes, $begin, $end - $begin) -eq 'Description') {
                if ($chunk -eq 'tEXt') {
                    $description = [Text.Encoding]::UTF8.GetString($bytes, $end + 1, $length - ($end + 1 - $begin))
                } else {
                    $raw = [IO.MemoryStream]::new($bytes, $end + 2, $length - ($end + 2 - $begin))
                    $zip = [IO.Compression.ZLibStream]::new($raw, [IO.Compression.CompressionMode]::Decompress)
                    $reader = [IO.StreamReader]::new($zip)
                    try { $description = $reader.ReadToEnd() } finally { $reader.Dispose() }
                }
                break
            }
        }
        $p += 12 + $length
    }
    if (!$description) { throw "Missing DMI Description: $file" }
    $width = [int][regex]::Match($description, '(?m)^\s*width\s*=\s*(\d+)').Groups[1].Value
    $height = [int][regex]::Match($description, '(?m)^\s*height\s*=\s*(\d+)').Groups[1].Value
    if ($width -ne 32 -or $height -ne 32) { throw "Expected 32x32 source, got $width x $height" }

    $index = 0
    $states = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($m in [regex]::Matches($description,'(?ms)^state = "([^"]*)"\r?\n(.*?)(?=^state = |^# END DMI)')) {
        $state = $m.Groups[1].Value
        $body = $m.Groups[2].Value
        $dirs = [int][regex]::Match($body, 'dirs = (\d+)').Groups[1].Value
        $frames = [int][regex]::Match($body, 'frames = (\d+)').Groups[1].Value
        $states.Add($state, [pscustomobject]@{Index=$index; Directions=$dirs; Frames=$frames})
        $index += $dirs * $frames
    }
    return $states
}

function Save-Text([string]$path, [string]$content) {
    $target = Join-Path $OutputRoot $path
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    [IO.File]::WriteAllText($target, $content.TrimEnd() + "`n", $utf)
}

$chooser = [IO.File]::ReadAllText((Join-Path $SourceDirectory 'chooser.dm'))
$declarations = [IO.File]::ReadAllText((Join-Path $SourceDirectory 'accessories.dm'))
$scope = [regex]::Match($chooser, '(?ms)^/datum/customizer_choice/bodypart_feature/hair/head/humanoid\r?\n\s*sprite_accessories = list\((.*?)^\s*\)')
if (!$scope.Success) { throw 'Could not find the Humen selector' }
$paths = [Collections.Generic.List[string]]::new()
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($m in [regex]::Matches($scope.Groups[1].Value, '(?m)^\s*/datum/sprite_accessory/hair/head/([a-zA-Z0-9_]+)\s*,?\s*(?://.*)?$')) {
    if ($seen.Add($m.Groups[1].Value)) { $paths.Add($m.Groups[1].Value) }
}
if ($paths.Count -ne 264 -or !$seen.Contains('bald')) { throw "Unexpected Humen selector count: $($paths.Count)" }

$types = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
foreach ($m in [regex]::Matches($declarations, '(?ms)^/datum/sprite_accessory/hair/head/([a-zA-Z0-9_]+)\s*\r?\n(.*?)(?=^/|\z)')) {
    $rawName = [regex]::Match($m.Groups[2].Value, '(?m)^\s*name\s*=\s*"([^"]+)"').Groups[1].Value
    if (!$rawName) { continue }
    $key = $m.Groups[1].Value
    if (!$types.ContainsKey($key)) {
        $types[$key] = [pscustomobject]@{ Name=''; State=''; Names=[Collections.Generic.List[string]]::new() }
    }
    $types[$key].Name = $rawName
    $types[$key].State = [regex]::Match($m.Groups[2].Value, '(?m)^\s*icon_state\s*=\s*"([^"]+)"').Groups[1].Value
    $types[$key].Names.Add($rawName)
}

function Read-Locale([string]$lang) {
    $dict = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $source = Join-Path $repo "Resources/Locale/$lang/accessories/human-hair.ftl"
    if (Test-Path -LiteralPath $source) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($source), '(?m)^marking-(HumanHair\w+)\s*=\s*([^\r\n]+)')) {
            $dict[$m.Groups[1].Value] = $m.Groups[2].Value.Trim()
        }
    }
    return ,$dict
}
$en = Read-Locale 'en-US'
$ru = Read-Locale 'ru-RU'
$typesByName = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($key in $paths) {
    if ($key -ceq 'bald') { continue }
    if (!$types.ContainsKey($key)) { throw "No accessory definition for $key" }
    $name = $types[$key].Name.Trim()
    if (!$typesByName.ContainsKey($name)) { $typesByName.Add($name, $key) }
}
# Earlier names on the three exact same DM paths are additional aliases, not fuzzy matches.
foreach ($key in $paths) {
    if ($key -ceq 'bald') { continue }
    foreach ($name in $types[$key].Names) {
        if (!$typesByName.ContainsKey($name.Trim())) { $typesByName.Add($name.Trim(), $key) }
    }
}
$aliases = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$russianByStyle = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($id in ($en.Keys | Sort-Object -CaseSensitive)) {
    if ($typesByName.ContainsKey($en[$id])) {
        $key = $typesByName[$en[$id]]
        $aliases[$id] = $key
        if ($ru.ContainsKey($id) -and !$russianByStyle.ContainsKey($key)) { $russianByStyle[$key] = $ru[$id] }
    }
}

$locator = 'Rockhill/Mobs/Species/RedmoonHuman/hair.rsi'
$rsi = Join-Path $OutputRoot "Resources/Textures/$locator"
[IO.Directory]::CreateDirectory($rsi) | Out-Null
$states = Open-Dmi (Join-Path $SourceDirectory 'human_hair.dmi')
$meta = [ordered]@{
    version = 1
    license = 'CC-BY-SA-3.0'
    copyright = 'Redmoon Keep and inherited Roguetown/Ratwood hair atlas contributors, see ATTRIBUTION.md next to hair.rsi.'
    size = @{x=32; y=32}
    states = [Collections.Generic.List[object]]::new()
}
$yaml = [Collections.Generic.List[string]]::new()
$yaml.Add(@"
- type: marking
  abstract: true
  id: RockhillRedmoonHairBase
  bodyPart: Hair
  groupWhitelist: [Human]
  randomWeight: 0
  sprites: []
  coloring:
    default:
      type: !type:CategoryColoring
        category: Hair
      fallbackTypes: []
      fallbackColor: '#574135'
"@)
$localeEn = [Collections.Generic.List[string]]::new()
$localeRu = [Collections.Generic.List[string]]::new()
$manifest = [Collections.Generic.List[string]]::new()
$manifest.Add("accessory_type`tmarking`tenglish_native_label`tdmi_state")
$manifest.Add("/datum/sprite_accessory/hair/head/bald`t<none>`tBald`t<none>")
$from = [Drawing.Bitmap]::new((Join-Path $SourceDirectory 'human_hair.dmi'))
try {
    $cellsPerSheetRow = [int]($from.Width / 32)
    foreach ($key in $paths) {
        if ($key -ceq 'bald') { continue }
        $accessory = $types[$key]
        $state = $accessory.State
        # Source declares nonexistent uppercase Zone. The atlas contains the dedicated braid
        # as well as an unrelated lowercase zone belonging to a different valid choice.
        if ($key -ceq 'gronnbraid' -and $state -ceq 'Zone') { $state = 'gronnbraid' }
        if (!$states.ContainsKey($state)) { throw "Missing exact state $state for $key" }
        $entry = $states[$state]
        if ($entry.Directions -ne 4 -or $entry.Frames -ne 1) { throw "Unexpected directions/frames for $key" }

        # BYOND and RSI store 4 directions South, North, East, West; preserve exact RGBA and no resampling.
        $image = [Drawing.Bitmap]::new(128, 32, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            for ($dir = 0; $dir -lt 4; $dir++) {
                $index = $entry.Index + $dir
                $sheetX = ($index % $cellsPerSheetRow) * 32
                $sheetY = [Math]::Floor($index / $cellsPerSheetRow) * 32
                $hasArt = $false
                for ($y = 0; $y -lt 32; $y++) {
                    for ($x = 0; $x -lt 32; $x++) {
                        $pixel = $from.GetPixel($sheetX + $x, $sheetY + $y)
                        if ($pixel.A -gt 0) { $hasArt = $true }
                        $image.SetPixel($dir * 32 + $x, $y, $pixel)
                    }
                }
                if (!$hasArt) { throw "Missing visible pixels for $key in direction $dir" }
            }
            $image.Save((Join-Path $rsi "$key.png"), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $image.Dispose() }

        $id = "RockhillRedmoonHair_$key"
        $meta.states.Add(@{name=$key; directions=4})
        $manifest.Add("/datum/sprite_accessory/hair/head/$key`t$id`t$($accessory.Name)`t$state")
        $yaml.Add("- type: marking`n  parent: RockhillRedmoonHairBase`n  id: $id`n  sprites:`n    - sprite: $locator`n      state: $key`n")
        $name = $accessory.Name
        $nameRu = if ($russianByStyle.ContainsKey($key)) { $russianByStyle[$key] } else { $null }
        if (!$nameRu) {
            $nameRu = switch ($key) {
                'short' { 'Короткие волосы' }
                'afro' { 'Афро' }
                'afro2' { 'Афро 2' }
                'afro_large' { 'Афро (пышное)' }
                'balding' { 'Залысины' }
                'braid' { 'Коса' }
                'shortbraid' { 'Короткая коса' }
                'front_braid' { 'Коса спереди' }
                'gronnbraid' { 'Коса Гронна' }
                'ponytail' { 'Конский хвост' }
                'zone' { 'Зона' }
                default { $null }
            }
        }
        if ($key -ceq 'gloomylong') {
            $name = 'Gloomy (Long I)'
            $nameRu = 'Мрачная причёска (длинная I)'
        } elseif ($key -ceq 'gloomy_long') {
            $name = 'Gloomy (Long II)'
            $nameRu = 'Мрачная причёска (длинная II)'
        }
        $localeEn.Add("marking-$id = $name`nmarking-$id-$key = $name")
        if ($nameRu) { $localeRu.Add("marking-$id = $nameRu`nmarking-$id-$key = $nameRu") }
    }
} finally { $from.Dispose() }

Save-Text "Resources/Textures/$locator/meta.json" ($meta | ConvertTo-Json -Depth 8)
Save-Text 'Resources/Textures/Rockhill/Mobs/Species/RedmoonHuman/hair-source.tsv' ($manifest -join "`n")
Save-Text 'Resources/Prototypes/Rockhill/redmoon_hair.yml' ('# Generated by Tools/Import-RockhillRedmoonHair.ps1.' + "`n" + ($yaml -join "`n"))
Save-Text 'Resources/Locale/en-US/rockhill/redmoon-hair.ftl' ($localeEn -join "`n`n")
Save-Text 'Resources/Locale/ru-RU/rockhill/redmoon-hair.ftl' ($localeRu -join "`n`n")

$catalog = [Collections.Generic.List[string]]::new()
$catalog.Add(@"
// Generated by Tools/Import-RockhillRedmoonHair.ps1; see RedmoonHuman/hair-source.tsv.
using System.Collections.Generic;

namespace Content.Shared.Rockhill;

public static partial class RockhillMedievalHair
{
    private static readonly HashSet<string> Catalog = new(StringComparer.Ordinal)
    {
"@)
foreach ($key in $paths) {
    if ($key -cne 'bald') { $catalog.Add(('        "RockhillRedmoonHair_' + $key + '",')) }
}
$catalog.Add(@"
    };

    private static readonly Dictionary<string, string> StockAliases = new(StringComparer.Ordinal)
    {
"@)
foreach ($key in ($aliases.Keys | Sort-Object -CaseSensitive)) {
    $catalog.Add(('        ["' + $key + '"] = "RockhillRedmoonHair_' + $aliases[$key] + '",'))
}
$catalog.Add("    };`n}")
Save-Text 'Content.Shared/Rockhill/RockhillMedievalHair.Catalog.cs' ($catalog -join "`n")
"Generated $($meta.states.Count) drawn styles; $($aliases.Count) exact legacy label aliases; $($localeRu.Count) Russian labels."
