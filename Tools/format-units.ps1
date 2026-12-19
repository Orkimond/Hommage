# Rewrites a units file in the readable house layout (one aligned line per unit, header comment).
# Values are copied exactly; the result is checked against the input before it is written.
#   .\format-units.ps1 -In "..\Assets\Hommage\Data\units edited 2.txt" -Out "..\Assets\Hommage\Data\units.json" -Note "balance change 8"
param([Parameter(Mandatory)] [string]$In, [Parameter(Mandatory)] [string]$Out, [string]$Note = "")

$ErrorActionPreference = "Stop"
$In = (Resolve-Path $In).Path
$Out = [IO.Path]::GetFullPath((Join-Path (Get-Location) $Out))
$enc = New-Object Text.UTF8Encoding $false
$src = Get-Content -Raw $In | ConvertFrom-Json

$hdr = @(
  "Hommage unit data. Edit these numbers to rebalance; the game and the simulator read this file.",
  "One line per unit. Each tier has a base unit and its upgrade.",
  "  cost     = gold to buy the unit (upgrading an owned unit costs upgrade cost - base cost)",
  "  building = gold for the building that unlocks it (for an upgrade: its upgrade building).",
  "             Tier 1 base units have no building cost: that building is owned from the start.",
  "  attack, health, keywords = combat stats",
  "Keywords: Armor x, Heavy (ignores all armor) / Heavy x, Pierce (always at least 1 damage), Spear, Shield,",
  "  Ranged, Half-Ranged, Flying, Mounted, Cleave, Heal x, Attacks x.",
  "Tuning rules: Spearman 3, Woodsman 2, Grunt 3 fixed; upgrade cost >= base cost + tier; building >= tier;",
  "  costs rise strictly with tier (base units vs base units, upgrades vs upgrades).",
  "History: Plan/plan.html, Balance log."
)
if ($Note) { $hdr += "Current values: $Note." }

$sb = New-Object Text.StringBuilder
[void]$sb.AppendLine("{")
[void]$sb.AppendLine('  "_comment": [')
for ($i = 0; $i -lt $hdr.Count; $i++) { [void]$sb.AppendLine('    "' + $hdr[$i].Replace('"', '\"') + '"' + $(if ($i -lt $hdr.Count - 1) { "," } else { "" })) }
[void]$sb.AppendLine('  ],')
[void]$sb.AppendLine('  "factions": [')
for ($fi = 0; $fi -lt $src.factions.Count; $fi++) {
  $f = $src.factions[$fi]
  [void]$sb.AppendLine('    {')
  [void]$sb.AppendLine('      "name": "' + $f.name + '",')
  [void]$sb.AppendLine('      "lines": [')
  for ($li = 0; $li -lt $f.lines.Count; $li++) {
    $l = $f.lines[$li]
    [void]$sb.AppendLine('        { "tier": ' + $l.tier + ',')
    foreach ($k in "base", "upgrade") {
      $u = $l.$k
      $name = ('"' + $u.name + '",').PadRight(20)
      $kw = '[' + (($u.keywords | ForEach-Object { '"' + $_ + '"' }) -join ', ') + ']'
      $label = ('"' + $k + '":').PadRight(10)
      $tail = if ($k -eq "base") { "," } else { " }" + $(if ($li -lt $f.lines.Count - 1) { "," } else { "" }) }
      $bld = if ($k -eq "base" -and [int]$l.tier -eq 1) { "                " } else { ('"building": {0,2}, ' -f [int]$u.building) }
      [void]$sb.AppendLine(('          {0} {{ "name": {1} "cost": {2,2}, {3}"attack": {4}, "health": {5,2}, "keywords": {6} }}{7}' -f $label, $name, [int]$u.cost, $bld, [int]$u.attack, [int]$u.health, $kw, $tail))
    }
  }
  [void]$sb.AppendLine('      ]')
  [void]$sb.AppendLine('    }' + $(if ($fi -lt $src.factions.Count - 1) { "," } else { "" }))
}
[void]$sb.AppendLine('  ]')
[void]$sb.AppendLine('}')
$text = $sb.ToString()

# Verify: every value except the (unused) T1 base building must match the input.
$new = $text | ConvertFrom-Json
foreach ($fi in 0..($src.factions.Count - 1)) { foreach ($li in 0..($src.factions[$fi].lines.Count - 1)) { foreach ($k in "base", "upgrade") {
  $a = $src.factions[$fi].lines[$li].$k; $b = $new.factions[$fi].lines[$li].$k
  foreach ($p in "name", "cost", "attack", "health") { if ("$($a.$p)" -ne "$($b.$p)") { throw "Mismatch: $($a.name) $p" } }
  if (-not ($k -eq "base" -and [int]$src.factions[$fi].lines[$li].tier -eq 1) -and "$($a.building)" -ne "$($b.building)") { throw "Mismatch: $($a.name) building" }
  if (($a.keywords -join "|") -ne ($b.keywords -join "|")) { throw "Mismatch: $($a.name) keywords" }
} } }
[IO.File]::WriteAllText($Out, $text, $enc)
"Wrote $Out (values verified)"
