# Balance benchmark: runs 1000 games per pairing (seed 2026), prints matchups and a per-unit rating,
# and with -Apply writes the suggested changes into units.json and appends them to Tools/balance-iterations.log.
#
#   value          = (damage dealt + healing + 0.5 * damage absorbed) per fight / unit cost
#   raw rating     = value / median value of all units
#   per opponent:  rating_vs = (value vs that opponent / median value) * sqrt(odds of winning that matchup), odds factor capped 0.33..3
#   adjusted       = fight-weighted average of rating_vs over the two other factions (mirror matches ignored)
#   adjusted >= 1.5        MASSIVE over  -> unit cost +1
#            1.2 .. 1.5    over          -> building +1
#            0.83 .. 1.2   ok
#            0.67 .. 0.83  under         -> building -1   (skipped for T1 base units: their building is free)
#            < 0.67        MASSIVE under -> unit cost -1  (minimum 1)
# Damping: only the MaxPerFaction most extreme actionable verdicts per faction are applied each round
# (single +-1 steps move win rates a lot, so applying everything at once overshoots).
param([int]$Games = 1000, [int]$Seed = 2026, [switch]$Apply, [string]$Label = "", [int]$MaxPerFaction = 2)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$unitsPath = Join-Path $root "Assets\Hommage\Data\units.json"
$logPath = Join-Path $PSScriptRoot "balance-iterations.log"

Push-Location (Join-Path $PSScriptRoot "Sim")
$out = dotnet run -c Release -- --games $Games --seed $Seed 2>&1
Pop-Location
$rep = ($out | Select-String "Report: (.*)").Matches[0].Groups[1].Value
$dir = Split-Path $rep

$m = Import-Csv "$dir\matchups.csv"
function Pair($a, $b) {
    $ab = $m | Where-Object { $_.faction_a -eq $a -and $_.faction_b -eq $b }
    $ba = $m | Where-Object { $_.faction_a -eq $b -and $_.faction_b -eq $a }
    ([double]$ab.wins_a + [double]$ba.wins_b) / ([double]$ab.games + [double]$ba.games)
}
$lines = New-Object System.Collections.Generic.List[string]
function Say([string]$s) { $lines.Add($s); Write-Output $s }

Say "Report: $rep"
$fw = @{}
Import-Csv "$dir\factions.csv" | ForEach-Object { $fw[$_.faction] = [double]$_.win_rate_vs_others }
Say ("FACTIONS vs others: " + (($fw.GetEnumerator() | Sort-Object Name | ForEach-Object { "{0} {1:P1}" -f $_.Name, $_.Value }) -join " | "))
$worst = 0
foreach ($pair in @(@("Humans","Elves"), @("Humans","Orcs"), @("Elves","Orcs"))) {
    $w = Pair $pair[0] $pair[1]
    $hi = [Math]::Max($w, 1 - $w); if ($hi -gt $worst) { $worst = $hi }
    $flag = if ($hi -ge 0.8) { "OVER 4:1" } elseif ($hi -ge 2/3) { "under 4:1" } else { "under 2:1" }
    Say ("  {0} {1:P1} - {2:P1} {3}   [{4}]" -f $pair[0], $w, (1 - $w), $pair[1], $flag)
}
Say ("  WORST MATCHUP {0:P1}" -f $worst)

$u = Import-Csv "$dir\units.csv" | ForEach-Object {
    $heal = if ($_.healing_per_fight) { [double]$_.healing_per_fight } else { 0 }
    $value = ([double]$_.damage_per_fight + $heal + 0.5 * [double]$_.damage_taken_per_fight) / [double]$_.cost
    [pscustomobject]@{ Faction = $_.faction; Tier = $_.tier; Unit = $_.unit; Cost = [int]$_.cost
        Kills = [double]$_.kills_per_fight; Dmg = [double]$_.damage_per_fight; Absorb = [double]$_.damage_taken_per_fight
        Heal = $heal; Surv = [double]$_.survival_rate; Value = $value }
}
$sorted = $u | Sort-Object Value
$median = $sorted[[int][Math]::Floor($sorted.Count / 2)].Value

# Matchup-aware adjustment from units_by_opponent.csv
$vs = Import-Csv "$dir\units_by_opponent.csv" | Where-Object { $_.faction -ne $_.opponent -and [double]$_.fielded -gt 0 } | ForEach-Object {
    $h = if ($_.healing_per_fight) { [double]$_.healing_per_fight } else { 0 }
    [pscustomobject]@{ Unit = $_.unit; Faction = $_.faction; Opp = $_.opponent; Fielded = [double]$_.fielded
        Value = ([double]$_.damage_per_fight + $h + 0.5 * [double]$_.damage_taken_per_fight) / [double]$_.cost }
}
$vsSorted = $vs | Sort-Object Value
$vsMedian = $vsSorted[[int][Math]::Floor($vsSorted.Count / 2)].Value
$adjOf = @{}
foreach ($g in ($vs | Group-Object Unit)) {
    $num = 0; $den = 0
    foreach ($r in $g.Group) {
        $w = Pair $r.Faction $r.Opp
        $odds = [Math]::Min(3, [Math]::Max(0.33, [Math]::Sqrt([Math]::Max($w, 0.001) / [Math]::Max(1 - $w, 0.001))))
        $num += $r.Fielded * ($r.Value / $vsMedian) * $odds; $den += $r.Fielded
    }
    $adjOf[$g.Name] = if ($den -gt 0) { $num / $den } else { 1 }
}

$json = [IO.File]::ReadAllText($unitsPath)
function Get-Field($name, $field) {
    $mm = [regex]::Match($json, '"name": "' + [regex]::Escape($name) + '",\s*"cost": (\d+),\s*"building": (\d+)')
    if ($field -eq "cost") { [int]$mm.Groups[1].Value } else { [int]$mm.Groups[2].Value }
}
function Set-Field($name, $field, $value) {
    $pat = '("name": "' + [regex]::Escape($name) + '",\s*"cost": )(\d+)(,\s*"building": )(\d+)'
    $script:json = [regex]::Replace($script:json, $pat, {
        param($x)
        if ($field -eq "cost") { $x.Groups[1].Value + $value + $x.Groups[3].Value + $x.Groups[4].Value }
        else { $x.Groups[1].Value + $x.Groups[2].Value + $x.Groups[3].Value + $value } })
}

Say ("UNITS (median value per gold {0:N3}; Adj = per-matchup rating x sqrt(odds), averaged over opponents)" -f $median)
Say ("  {0,-7} {1,-4} {2,-17} {3,4} {4,4} {5,6} {6,6} {7,6} {8,5} {9,5} {10,5}  {11}" -f "Faction","Tier","Unit","Cost","Bldg","Dmg","Absorb","Heal","Surv","Raw","Adj","Verdict")
$changes = @()
foreach ($x in $u) {
    $raw = $x.Value / $median
    $adj = $adjOf[$x.Unit]
    $bldg = Get-Field $x.Unit "building"
    $t1base = $x.Tier -eq "1"
    $verdict = "ok"
    if ($adj -ge 1.5) { $verdict = "MASSIVE over: cost {0}->{1}" -f $x.Cost, ($x.Cost + 1); $changes += ,@($x.Unit, "cost", ($x.Cost + 1), $x.Faction, [Math]::Abs([Math]::Log($adj))) }
    elseif ($adj -ge 1.2) {
        if ($t1base) { $verdict = "over: building +1 (no effect on T1 base; skipped)" }
        else { $verdict = "over: building {0}->{1}" -f $bldg, ($bldg + 1); $changes += ,@($x.Unit, "building", ($bldg + 1), $x.Faction, [Math]::Abs([Math]::Log($adj))) } }
    elseif ($adj -lt 0.67) {
        if ($x.Cost -le 1) { $verdict = "MASSIVE under but cost already 1" }
        else { $verdict = "MASSIVE under: cost {0}->{1}" -f $x.Cost, ($x.Cost - 1); $changes += ,@($x.Unit, "cost", ($x.Cost - 1), $x.Faction, [Math]::Abs([Math]::Log($adj))) } }
    elseif ($adj -lt 0.83) {
        if ($t1base) { $verdict = "under: building -1 (no effect on T1 base; skipped)" }
        elseif ($bldg -le 1) { $verdict = "under but building already 1" }
        else { $verdict = "under: building {0}->{1}" -f $bldg, ($bldg - 1); $changes += ,@($x.Unit, "building", ($bldg - 1), $x.Faction, [Math]::Abs([Math]::Log($adj))) } }
    Say ("  {0,-7} {1,-4} {2,-17} {3,4} {4,4} {5,6:N2} {6,6:N2} {7,6:N2} {8,5:P0} {9,5:N2} {10,5:N2}  {11}" -f $x.Faction, $x.Tier, $x.Unit, $x.Cost, $bldg, $x.Dmg, $x.Absorb, $x.Heal, $x.Surv, $raw, $adj, $verdict)
}

$picked = @()
foreach ($g in ($changes | Group-Object { $_[3] })) { foreach ($c in ($g.Group | Sort-Object { $_[4] } -Descending | Select-Object -First $MaxPerFaction)) { $picked += ,$c } }
Say ("CHOSEN (max {0} per faction): {1}" -f $MaxPerFaction, (($picked | ForEach-Object { "$($_[0]) $($_[1])=$($_[2])" }) -join ", "))
if ($Apply) {
    $changes = $picked
    foreach ($c in $changes) { Set-Field $c[0] $c[1] $c[2] }
    [IO.File]::WriteAllText($unitsPath, $json, (New-Object Text.UTF8Encoding $false))
    Say ("APPLIED {0} changes: {1}" -f $changes.Count, (($changes | ForEach-Object { "$($_[0]) $($_[1])=$($_[2])" }) -join ", "))
}
Add-Content -Path $logPath -Value (@("===== $(Get-Date -Format 'yyyy-MM-dd HH:mm') $Label") + $lines + "")
