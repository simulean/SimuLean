# The core-only run: the project without its content packs must compile and pass its EditMode tests, and the tests it
# ignores must be exactly those marked as needing a pack ([RequiresPack] / RequiresPackAttribute.NeedPackOf).
#   powershell -File Tools/Packs/core-only-run.ps1 [-Out <folder>] [-InstallFrom <folder of pack archives>]
# It mirrors the working tree, without Assets/SimuLean.Packs/, into <Out>/project (default: the temp folder; a second
# run reuses that copy's Library, so only the first one pays the import) and runs the tests there in batch mode. The
# open editor is not touched: the copy is another project. Exit code 0 when the run is clean.
# With -InstallFrom the packs are first installed into the copy from a folder of release archives (a release's dry run
# leaves them in <its output>/release): the editor's own install (PackInstaller), its source that folder instead of the
# release's address. The copy takes the folder's table and version as its release constants, so the archives are checked
# as a download would be; the tests of the installed packs then run instead of being ignored.
param([string]$Out = (Join-Path ([IO.Path]::GetTempPath()) 'simulean-core-only'), [string]$InstallFrom = '')
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$dst = Join-Path $Out 'project'
New-Item -ItemType Directory -Force $dst | Out-Null
$generated = 'Library', 'Temp', 'Logs', 'obj', 'UserSettings'
$skip = @("$src\.git", "$src\Assets\SimuLean.Packs") + ($generated | ForEach-Object { "$src\$_"; "$dst\$_" })
# the packs an earlier run installed into the copy: the mirror leaves an excluded folder where it is
foreach ($left in "$dst\Assets\SimuLean.Packs", "$dst\Assets\SimuLean.Packs.meta") {
    if (Test-Path $left) { Remove-Item $left -Recurse -Force }
}
robocopy $src $dst /MIR /XD @skip /XF 'SimuLean.Packs.meta' /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Write-Host "robocopy failed ($LASTEXITCODE)" -ForegroundColor Red; exit 1 }
if (Test-Path "$dst\Assets\SimuLean.Packs") { Write-Host 'the copy still has a packs folder' -ForegroundColor Red; exit 1 }

$unity = $env:UNITY_EDITOR_PATH
if (-not $unity) {
    $ver = (Select-String -Path "$dst\ProjectSettings\ProjectVersion.txt" -Pattern '^m_EditorVersion:\s*(\S+)').Matches[0].Groups[1].Value
    $unity = "C:\Program Files\Unity\Hub\Editor\$ver\Editor\Unity.exe"
}
if (-not (Test-Path $unity)) { Write-Host "Unity editor not found at '$unity' (set UNITY_EDITOR_PATH)" -ForegroundColor Red; exit 1 }
if ($InstallFrom) {
    $InstallFrom = (Resolve-Path $InstallFrom).Path
    $manifest = @(Get-ChildItem $InstallFrom -Filter 'SimuLean-packs-*.json')
    if ($manifest.Count -ne 1) { Write-Host "$InstallFrom must hold one SimuLean-packs-<version>.json" -ForegroundColor Red; exit 1 }
    $version = (Get-Content $manifest[0].FullName -Raw | ConvertFrom-Json).version
    Copy-Item $manifest[0].FullName "$dst\Assets\SimuLean.Unity\Core\PackArchives.json" -Force
    $versionPath = "$dst\Assets\SimuLean.Net\Serialization\SimuLeanVersion.cs"
    $code = [IO.File]::ReadAllText($versionPath)
    [IO.File]::WriteAllText($versionPath, [regex]::Replace($code, '(public const string Current = ")[^"]*(")', "`${1}$version`${2}"))
    $installLog = Join-Path $Out 'packs-install.log'
    $p = Start-Process -FilePath $unity -PassThru -Wait -ArgumentList @('-batchmode', '-projectPath', "`"$dst`"", '-executeMethod',
        'SimuLean.Unity.Editor.PackInstaller.InstallFromCommandLine', '-packSource', "`"$InstallFrom`"", '-quit', '-logFile', "`"$installLog`"")
    Select-String -Path $installLog -Pattern '\[SimuLean\] (pack |no pack)' | ForEach-Object { Write-Host "  $($_.Line)" }
    if ($p.ExitCode -ne 0) { Write-Host "the packs were not installed (exit $($p.ExitCode); log: $installLog)" -ForegroundColor Red; exit 1 }
}
$results = Join-Path $Out 'editmode-results.xml'
$log = Join-Path $Out 'unity.log'
Remove-Item $results -ErrorAction SilentlyContinue
$started = Get-Date
$p = Start-Process -FilePath $unity -PassThru -Wait -ArgumentList @('-batchmode', '-projectPath', "`"$dst`"", '-runTests',
    '-testPlatform', 'EditMode', '-testResults', "`"$results`"", '-logFile', "`"$log`"")
Write-Host "exit $($p.ExitCode) after $([int]((Get-Date) - $started).TotalMinutes) min; log: $log"
if (-not (Test-Path $results)) {
    Select-String -Path $log -Pattern 'error CS\d+|Scripts have compiler errors|Aborting batchmode' | Select-Object -First 20 |
        ForEach-Object { Write-Host "  $($_.Line)" -ForegroundColor Red }
    Write-Host 'no test results: the core does not compile or the run did not start' -ForegroundColor Red; exit 1
}
[xml]$x = Get-Content $results -Raw
$run = $x.'test-run'
Write-Host "$($run.total) tests: $($run.passed) passed, $($run.failed) failed, $($run.skipped) skipped"
$bad = 0
foreach ($t in $x.SelectNodes("//test-case[@result='Failed']")) {
    Write-Host "  FAIL $($t.fullname): $(($t.failure.message.'#cdata-section' -split "`n")[0])" -ForegroundColor Red; $bad++
}
$byPack = @{}
foreach ($t in $x.SelectNodes("//test-case[@result='Skipped']")) {
    $why = "$($t.reason.message.'#cdata-section')".Trim()
    if ($why -match '^needs the (\w+) pack, which is not in this project$') { $byPack[$Matches[1]] = 1 + [int]$byPack[$Matches[1]] }
    else { Write-Host "  SKIPPED for another reason: $($t.fullname): $why" -ForegroundColor Red; $bad++ }
}
foreach ($k in ($byPack.Keys | Sort-Object)) { Write-Host "  ignored, needs $k`: $($byPack[$k])" }
if ($bad -gt 0) { Write-Host "core-only run: $bad problem(s)" -ForegroundColor Red; exit 1 }
Write-Host "$(if ($InstallFrom) { 'run with the packs installed from their archives' } else { 'core-only run' }): clean" -ForegroundColor Green
