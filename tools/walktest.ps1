# Walk tester: runs the game hidden (its window is hidden by the mod as soon as it appears) and silent, loads save slot 0 read-only, visits every floor and
# walk-to's every scanner entry, then writes I.am.Setsuna\UserData\SetsunaAccess\walktest\report.txt.
#
#   powershell -ExecutionPolicy Bypass -File tools\walktest.ps1                     every floor
#   powershell -ExecutionPolicy Bypass -File tools\walktest.ps1 -Floors MA_0032_02,MA_0003_01 -Targets 5
#
# Safety: refuses if the game is already running; backs up and hashes the save folders first and checks them after;
# kills only the process it started, and only after the time limit.
param(
    [string]$Floors = "",
    [int]$Targets = 0,
    [double]$Speed = 2,
    [int]$Minutes = 240
)
$ErrorActionPreference = "Stop"
$game = "E:\modgames\setsuna\I.am.Setsuna"
$out = Join-Path $game "UserData\SetsunaAccess\walktest"
$saveDirs = @("$env:APPDATA\Steam\CODEX\441830\remote", (Join-Path ([Environment]::GetFolderPath("MyDocuments")) "my games\Setsuna"))

if (Get-Process SETSUNA -ErrorAction SilentlyContinue) { Write-Host "The game is running - not starting a test."; exit 1 }

function Get-Hashes {
    $h = @{}
    foreach ($d in $saveDirs) {
        if (Test-Path $d) { Get-ChildItem $d -File -Recurse | ForEach-Object { $h[$_.FullName] = (Get-FileHash $_.FullName -Algorithm SHA256).Hash } }
    }
    return $h
}

# Back up the saves.
$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$backup = "E:\modgames\setsuna\save_backups\walktest_$stamp"
New-Item -ItemType Directory -Force $backup | Out-Null
$i = 0
foreach ($d in $saveDirs) { if (Test-Path $d) { Copy-Item $d (Join-Path $backup "dir$i") -Recurse }; $i++ }
$before = Get-Hashes
Write-Host "Saves backed up to $backup ($($before.Count) files hashed)."

# Not -batchmode: the game waits on end-of-frame, which batch mode never reaches.
$argList = @("-screen-fullscreen", "0", "-screen-width", "320", "-screen-height", "180", "--setsuna-walktest", "--walktest-speed=$Speed")
if ($Floors) { $argList += "--walktest-floors=$Floors" }
if ($Targets -gt 0) { $argList += "--walktest-targets=$Targets" }

$p = Start-Process -FilePath (Join-Path $game "SETSUNA.exe") -WorkingDirectory $game -ArgumentList $argList -WindowStyle Hidden -PassThru
Write-Host "Started test game, process $($p.Id). Limit $Minutes minutes."
$deadline = (Get-Date).AddMinutes($Minutes)
$log = Join-Path $out "walktest.log"
$shown = 0
while (-not $p.HasExited) {
    Start-Sleep -Seconds 5
    if (Test-Path $log) {
        $lines = @(Get-Content $log)
        for ($k = $shown; $k -lt $lines.Count; $k++) { Write-Host $lines[$k] }
        $shown = $lines.Count
    }
    if ((Get-Date) -gt $deadline) { Write-Host "Time limit reached; stopping process $($p.Id)."; Stop-Process -Id $p.Id -Force; break }
}

# Check the saves weren't touched.
$after = Get-Hashes
$changed = @()
foreach ($k in $before.Keys) { if (-not $after.ContainsKey($k) -or $after[$k] -ne $before[$k]) { $changed += $k } }
foreach ($k in $after.Keys) { if (-not $before.ContainsKey($k)) { $changed += $k } }
if ($changed.Count -gt 0) {
    Write-Host "WARNING: save files changed: $($changed -join ', '). Restoring from $backup."
    $i = 0
    foreach ($d in $saveDirs) { $src = Join-Path $backup "dir$i"; if (Test-Path $src) { Copy-Item (Join-Path $src "*") $d -Recurse -Force }; $i++ }
} else { Write-Host "Saves unchanged." }

$report = Join-Path $out "report.txt"
if (Test-Path $report) { Write-Host "`n----- report.txt -----"; Get-Content $report | Select-Object -First 80 } else { Write-Host "No report written." }
