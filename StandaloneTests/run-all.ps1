# Runs every standalone (headless, no Unity) suite: the reference models against their
# baselines, then the unit suites. Exit code 1 if any suite fails.
#   powershell -ExecutionPolicy Bypass -File StandaloneTests/run-all.ps1 [-Serial] [-Docs] [suite arguments]
# -Docs runs only the suites that read documents ($docSuites) and the checks below them: enough when nothing but
# Markdown changed since a full pass (the test gate decides that; .claude/hooks/test-gate.ps1).
# One build first: StandaloneTests.proj builds the engine library once (Engine/Engine.csproj, referenced by every suite
# through Tests.props) and the suites in parallel, in a single MSBuild run;
# then the built suites run in parallel, their output printed in suite order; -Serial runs them
# one by one. SIMULEAN_TEST_JOBS=<n> (environment, so that the commit gate has it too) builds and runs at most n at a
# time: every suite still runs, on a computer whose memory is taken by open editors.
# The EditMode layer runs in Unity (batch mode, the editor must be closed):
#   Unity.exe -batchmode -runTests -projectPath . -testPlatform EditMode -testResults results.xml
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$suites = @('referencemodels', 'bugfixtests', 'stackertests', 'sourcestatstests', 'listtests', 'seedtests', 'resourcetests', 'propertytests', 'expressiontests', 'optimizationtests', 'experimenttests', 'probabilitytests', 'componenttests', 'fittingtests', 'resultstests', 'tasknetworktests', 'livetests', 'navaltests', 'datatests', 'signaltests', 'warehousetests', 'storagepickingtests', 'worksequencetests', 'asrstests', 'linesupplytests', 'milkruntests', 'sequencingtests', 'setuptests', 'preemptiontests', 'traffictests', 'primitivetests', 'allocationtests', 'planningtests', 'roundtests', 'energytests', 'railtests', 'carriertests', 'choicetests', 'logictests', 'maxwaittests', 'agentinterfacetests', 'runnertests', 'versiontests', 'conformancetests', 'moduletests', 'continuoustests', 'gistests', 'drawingtests', 'extractiontests', 'docsymboltests', 'architecturelint')
# The suites whose verdict depends on a Markdown file's text. A suite that starts reading one must be added here, or
# the gate's documents-only run would skip it.
$docSuites = @('agentinterfacetests', 'docsymboltests')
$serial = $args -contains '-Serial'
$docsOnly = $args -contains '-Docs'
$suiteArgs = @($args | Where-Object { $_ -ne '-Serial' -and $_ -ne '-Docs' })
$failed = @()
$jobs = 0   # 0: all at once
if ($env:SIMULEAN_TEST_JOBS -and (-not [int]::TryParse($env:SIMULEAN_TEST_JOBS, [ref]$jobs) -or $jobs -lt 1)) {
    Write-Host "run-all.ps1: SIMULEAN_TEST_JOBS is '$($env:SIMULEAN_TEST_JOBS)': a whole number from 1 on is expected" -ForegroundColor Red; exit 1
}

# Every suite folder is listed above (perfbench is a benchmark, built but not run; Engine is the library).
$folders = @(Get-ChildItem -Path $root -Directory | Where-Object { Test-Path (Join-Path $_.FullName "$($_.Name).csproj") } |
             ForEach-Object { $_.Name } | Where-Object { $_ -notin @('perfbench', 'Engine') })
$unlisted = @($folders | Where-Object { $_ -notin $suites })
if ($unlisted.Count -gt 0) { Write-Host "run-all.ps1: suite(s) not in its list: $($unlisted -join ', ')" -ForegroundColor Red; exit 1 }

# $docSuites is complete: no other suite names a Markdown file (but CLAUDE.md, by which the suites find the root).
$readers = @()
foreach ($s in @($suites | Where-Object { $_ -notin $docSuites })) {
    $sources = @(Get-ChildItem -Path (Join-Path $root $s) -Recurse -Filter '*.cs' | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
    foreach ($f in $sources) {
        $names = @([regex]::Matches([IO.File]::ReadAllText($f.FullName), '"[^"\r\n]*\.md"') | ForEach-Object { $_.Value } | Where-Object { $_ -ne '"CLAUDE.md"' })
        if ($names.Count -gt 0) { $readers += "$s ($($f.Name): $(($names | Select-Object -Unique) -join ', '))" }
    }
}
if ($readers.Count -gt 0) {
    Write-Host "run-all.ps1: suite(s) that read a Markdown file and are not in `$docSuites: $($readers -join '; ')" -ForegroundColor Red
    exit 1
}

if ($docsOnly) { $suites = $docSuites }
Write-Host '== build' -ForegroundColor Cyan
$ErrorActionPreference = 'Continue'   # Windows PowerShell 5.1 turns a native command's stderr into errors
# documents only: its two suites, one after the other (each build also builds the engine library they share)
$projects = if ($docsOnly) { @($suites | ForEach-Object { Join-Path $root "$_/$_.csproj" }) } else { @(Join-Path $root 'StandaloneTests.proj') }
foreach ($project in $projects) {
    $build = & dotnet build $project $(if ($jobs -gt 0) { "-m:$jobs" } else { '-m' }) -v quiet --nologo -clp:NoSummary 2>&1 | ForEach-Object { "$_" }
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        $build | Where-Object { $_ -match 'error' } | Select-Object -Unique | Write-Host
        Write-Host "FAILED: build (dotnet build $project, exit $code)" -ForegroundColor Red
        exit 1
    }
}
$ErrorActionPreference = 'Stop'

function Get-SuiteDll([string]$s) { return Join-Path $root "$s/bin/Debug/net10.0/$s.dll" }

if ($serial) {
    foreach ($s in $suites) {
        Write-Host "== $s" -ForegroundColor Cyan
        dotnet (Get-SuiteDll $s) @suiteArgs
        if ($LASTEXITCODE -ne 0) { $failed += $s }
    }
} else {
    $out = Join-Path ([IO.Path]::GetTempPath()) ("simulean-run-all-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $out | Out-Null
    $quoted = @($suiteArgs | ForEach-Object { '"' + ($_ -replace '"', '\"') + '"' }) -join ' '
    $procs = @{}
    try {
        foreach ($s in $suites) {
            while ($jobs -gt 0 -and @($procs.Values | Where-Object { -not $_.HasExited }).Count -ge $jobs) { Start-Sleep -Milliseconds 50 }
            $argLine = "`"$(Get-SuiteDll $s)`" $quoted"
            $procs[$s] = Start-Process -FilePath 'dotnet' -ArgumentList $argLine -NoNewWindow -PassThru `
                -RedirectStandardOutput (Join-Path $out "$s.out") -RedirectStandardError (Join-Path $out "$s.err")
            [void]$procs[$s].Handle   # Windows PowerShell 5.1: without the handle cached now, ExitCode reads null later
        }
        foreach ($s in $suites) {
            $p = $procs[$s]
            $p.WaitForExit()
            Write-Host "== $s" -ForegroundColor Cyan
            Get-Content (Join-Path $out "$s.out") | Write-Host
            $err = Join-Path $out "$s.err"
            if ((Test-Path $err) -and (Get-Item $err).Length -gt 0) { Get-Content $err | Write-Host }
            if ($p.ExitCode -ne 0) { $failed += $s }
        }
    } finally {
        foreach ($p in $procs.Values) { if (-not $p.HasExited) { $p.Kill() } }
        Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
    }
}
# The agents' command reference (docs/agents/commands.md) is generated from the code: it must be current
# (Tools/Docs/command_reference.py). Needs Python; skipped without it.
Write-Host '== commandreference' -ForegroundColor Cyan
if (Get-Command python -ErrorAction SilentlyContinue) {
    python (Join-Path $root '../Tools/Docs/command_reference.py') --check   # '/': a separator on every OS
    if ($LASTEXITCODE -ne 0) { $failed += 'commandreference' }
} else { Write-Host '  skipped: no python on the PATH' }
# A translated document (the practicals of the Education pack) has the figures, tables, code and screen names of its
# original: Tools/Docs/translations.py. Needs Python; without the pack there is nothing to compare.
Write-Host '== translations' -ForegroundColor Cyan
if (Get-Command python -ErrorAction SilentlyContinue) {
    python (Join-Path $root '../Tools/Docs/translations.py')
    if ($LASTEXITCODE -ne 0) { $failed += 'translations' }
} else { Write-Host '  skipped: no python on the PATH' }
# The Python module that evaluates models (Tools/Python), against the runner of these sources. Needs Python; skipped without it.
Write-Host '== python' -ForegroundColor Cyan
if (Get-Command python -ErrorAction SilentlyContinue) {
    dotnet build (Join-Path $root '../Tools/Runner/simulean.csproj') -c Release -v q --nologo
    $built = $LASTEXITCODE -eq 0
    # beside it there may be those published for other systems
    $runner = 'simulean.exe', 'simulean' | ForEach-Object { Join-Path $root "../Tools/Runner/bin/Release/net10.0/$_" } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $built -or -not $runner) { $failed += 'python' }
    else {
        python (Join-Path $root '../Tools/Python/test_simulean.py') $runner
        if ($LASTEXITCODE -ne 0) { $failed += 'python' }
    }
} else { Write-Host '  skipped: no python on the PATH' }
# The healthcare showcase tables (Tools/Healthcare/listgen.py): a fixed seed gives the same bytes, the committed
# tables are current and every value is inside its declared range. Needs Python; skipped without it.
Write-Host '== listgen' -ForegroundColor Cyan
if (Get-Command python -ErrorAction SilentlyContinue) {
    python (Join-Path $root '../Tools/Healthcare/listgen.py') --check
    if ($LASTEXITCODE -ne 0) { $failed += 'listgen' }
} else { Write-Host '  skipped: no python on the PATH' }
# Which library folders go to which content pack (Assets/SimuLean.Unity/Core/PackContents.json) is generated from the
# tree by Tools/Packs/classify.py: a change of code or scenes that moves a folder must regenerate it. Needs Python.
Write-Host '== packcontents' -ForegroundColor Cyan
if (Get-Command python -ErrorAction SilentlyContinue) {
    python (Join-Path $root '../Tools/Packs/classify.py') --check
    if ($LASTEXITCODE -ne 0) { $failed += 'packcontents' }
} else { Write-Host '  skipped: no python on the PATH' }
# What the public repository would get: no deny term, development tag or leak (tracker ids, agent-run notes, case hints,
# Spanish, simulator names, sections only the development text has) in the export of the working tree - caught when written, not at release
# time. Only in the development repository (the release tools are not exported).
$export = Join-Path $root '../Tools/Release/export_public.py'
if (Test-Path $export) {
    Write-Host '== publicexport' -ForegroundColor Cyan
    if (Get-Command python -ErrorAction SilentlyContinue) {
        python $export --gate
        if ($LASTEXITCODE -ne 0) { $failed += 'publicexport' }
    } else { Write-Host '  skipped: no python on the PATH' }
}
# The Word and HTML versions of the practicals (Tools/Education) lose nothing of their Markdown. Only in the development
# repository; the test skips itself, and says so, without python-docx and markdown.
$practicals = Join-Path $root '../Tools/Education/test_export_practicals.py'
if (Test-Path $practicals) {
    Write-Host '== practicals' -ForegroundColor Cyan
    if (Get-Command python -ErrorAction SilentlyContinue) {
        python $practicals
        if ($LASTEXITCODE -ne 0) { $failed += 'practicals' }
    } else { Write-Host '  skipped: no python on the PATH' }
}
if ($failed.Count -gt 0) { Write-Host "FAILED: $($failed -join ', ')" -ForegroundColor Red; exit 1 }
Write-Host $(if ($docsOnly) { 'The suites that read documents passed.' } else { 'All suites passed.' }) -ForegroundColor Green
