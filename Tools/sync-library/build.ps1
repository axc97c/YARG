<#
Builds the sync library of the server repository and puts the DLL in the game. Run it when something changed there, then
run the EditMode tests. "Product version" in the properties of the DLL has the commit it was built from.
#>
param([string] $Server = 'D:\Projects\RockHeroServer-installer')
$ErrorActionPreference = 'Stop'

$project = "$Server\src\RockHero.Sync"
if (git -C $Server status --porcelain -- src/RockHero.Sync) { Write-Warning 'The library has changes that are not committed.' }

$out = Join-Path ([IO.Path]::GetTempPath()) "rockhero-sync-$PID"
try {
    dotnet build $project -c Release -o $out --verbosity quiet -p:DebugType=none
    if ($LASTEXITCODE) { throw 'The library could not be built.' }
    # Only this one: the game has its own Newtonsoft.Json
    Copy-Item "$out\RockHero.Sync.dll" "$PSScriptRoot\..\..\Assets\Plugins\RockHeroSync"
    (Get-Item "$out\RockHero.Sync.dll").VersionInfo.ProductVersion
} finally {
    Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
}
