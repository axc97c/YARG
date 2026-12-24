<#
Starts Rock Hero for remote control: minimised, silent, and on a copy of the save data. See docs/remote-control.md.
Returns once the game is in the menus and answers requests. Close the game with stop.ps1.
#>
param(
    [string] $Game = 'E:\Games\RockHero\RockHero\RockHero.exe',
    [int] $Port = 8765,
    # Overwritten with the real save data at every start, unless -KeepData is given
    [string] $Data = "$env:TEMP\RockHero-remote-$Port",
    [switch] $KeepData
)
$ErrorActionPreference = 'Stop'

if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) {
    throw "Port $Port is in use, perhaps by another remote game. Pick another one with -Port."
}

if (-not $KeepData) {
    robocopy "$env:USERPROFILE\AppData\LocalLow\YARC\YARG\release" $Data /E /XD logs replays | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the save data to $Data failed." }

    $settings = Get-Content "$Data\settings.json" -Raw | ConvertFrom-Json
    $settings.MasterMusicVolume = 0
    $settings.FullscreenMode = 3 # Windowed
    $settings.Resolution = @{ width = 1280; height = 720 }
    $settings | ConvertTo-Json -Depth 50 | Set-Content "$Data\settings.json"
}

# Unity keeps the window mode and size in the registry, where the normal game reads them too. stop.ps1 puts them back.
# An existing file is from a remote game that is still running or was never stopped, so it has the right values.
$display = "$env:TEMP\RockHero-display-settings.json"
if (-not (Test-Path $display)) {
    Get-ItemProperty HKCU:\Software\YARC\YARG | Select-Object 'Screenmanager*', 'UnitySelectMonitor*' |
        ConvertTo-Json | Set-Content $display
}

$process = Start-Process $Game -PassThru -WindowStyle Minimized -ArgumentList (
    "-remote-control $Port -persistent-data-path `"$Data`" -screen-fullscreen 0 -screen-width 1280 -screen-height 720")

$deadline = (Get-Date).AddMinutes(3)
do {
    Start-Sleep 1
    if ($process.HasExited) { throw "The game closed while starting. See $Data\logs." }
    if ((Get-Date) -gt $deadline) { throw "The game doesn't answer. See $Data\logs, and close it with stop.ps1." }
    try { $state = Invoke-RestMethod "http://127.0.0.1:$Port/state" -TimeoutSec 5 } catch { $state = $null }
} until ($state.scene -eq 'Menu' -and -not $state.loading)

"Rock Hero is running on http://127.0.0.1:$Port (process $($process.Id)), with its data in $Data"

# Robocopy leaves a code above 0 behind even when all went well
exit 0
