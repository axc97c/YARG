<#
Closes a game started with start.ps1 and puts back the display settings of the normal game.
#>
param([int] $Port = 8765)
$ErrorActionPreference = 'Stop'

function Get-RemoteGame($pattern) {
    Get-CimInstance Win32_Process -Filter "Name = 'RockHero.exe'" | Where-Object CommandLine -Match $pattern
}

$game = Get-RemoteGame "-remote-control $Port "
if ($game) {
    try { Invoke-RestMethod "http://127.0.0.1:$Port/quit" -Method Post -TimeoutSec 5 | Out-Null } catch { Write-Warning "The game refused to quit: $_" }
    Wait-Process -Id $game.ProcessId -Timeout 20 -ErrorAction SilentlyContinue
    if (Get-Process -Id $game.ProcessId -ErrorAction SilentlyContinue) {
        Write-Warning 'The game did not close by itself, so it was ended.'
        Stop-Process $game.ProcessId -Force
        Wait-Process -Id $game.ProcessId -ErrorAction SilentlyContinue
    }
}

$display = "$env:TEMP\RockHero-display-settings.json"
if ((Test-Path $display) -and -not (Get-RemoteGame '-remote-control ')) {
    foreach ($value in (Get-Content $display -Raw | ConvertFrom-Json).PSObject.Properties) {
        Set-ItemProperty HKCU:\Software\YARC\YARG $value.Name ([int] $value.Value) -Type DWord
    }
    Remove-Item $display
}
