<#
Makes a Git worktree of the game in .worktrees\<name>, on a new branch codex/<name> from master, that Unity can open right away.
It copies what Git doesn't track but Unity or the game needs, above all the import cache in Library (about 6 GB), so nothing is
imported again. Close Unity first: the cache can't be copied while it is in use.
Remove one with: git worktree remove --force .worktrees\<name>
#>
param([Parameter(Mandatory)] [ValidatePattern('^[\w.-]+$')] [string] $Name, [string] $Branch = "codex/$Name")
$ErrorActionPreference = 'Stop'

# The main checkout, also when this is run from a worktree
$main = Split-Path (git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir)
$new = Join-Path $main ".worktrees\$Name"
if (Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object { $_.CommandLine -replace '/', '\' -match [regex]::Escape($main) + '["\s]' }) {
    throw "Unity has $main open. Close it first."
}

git -C $main worktree add $new -b $Branch master
if ($LASTEXITCODE) { throw 'The worktree could not be made.' }
# YARG.Core comes from the main checkout, which has every commit that master uses. Git only allows that when asked.
git -C $new -c protocol.file.allow=always submodule update --init
if ($LASTEXITCODE) { throw 'YARG.Core could not be checked out.' }

$skip = '^(\.worktrees|Temp|Logs|\.idea|\.vs|_venues)/|\.(csproj|slnx|sln)$|(^|/)(__pycache__|bin|obj)/$'
$ignored = git -C $main -c core.quotePath=false ls-files --others --ignored --exclude-standard --directory | Where-Object { $_ -notmatch $skip }
foreach ($path in $ignored) {
    $from, $to = (Join-Path $main $path), (Join-Path $new $path)
    if ($path.EndsWith('/')) {
        # Not the compiled code: it has the path of its checkout built in, so tests would read the files of the wrong one
        robocopy $from.TrimEnd('\', '/') $to.TrimEnd('\', '/') /E /MT:32 /R:1 /W:1 /NFL /NDL /NJH /NJS /NP /XD "$main\Library\Bee" "$main\Library\ScriptAssemblies" | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "$path could not be copied." }
    } else {
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Copy-Item -LiteralPath $from $to
    }
}
"Ready: $new, on branch $Branch"
exit 0
