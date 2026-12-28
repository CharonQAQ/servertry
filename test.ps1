param([switch]$Quick,[switch]$Probe)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    . .\build.ps1
    & $csc /nologo /codepage:65001 /out:bin\Verify.exe tests\Verify.cs
    if ($LASTEXITCODE) { throw 'verify build' }
    & .\bin\Verify.exe .\bin\servertry.exe
    if ($LASTEXITCODE) { throw 'verify' }
    $worker = (Get-Content .\src\RouteWorker.cs -Encoding UTF8 -Raw).Replace('new DisplayApi()', 'new FakeApi()').Replace('Idle.TryRead(out last)','((last=1)==1)').Replace('Idle.TryRead(out tick)','((tick=1)==1)').Replace('@"Software\ZhuangSi"', '@"Software\ZhuangSi\CheckWorker60"')
    $worker = $worker.Replace('internal static string Approved(){','internal static string Approved(){return DisplayPlan.Inspect(new FakeApi()).Key;} internal static string UnusedApproved(){')
    if (!$worker.Contains('new FakeApi()') -or $worker.Contains('new DisplayApi()')) { throw 'unsafe mock' }
    Set-Content .\bin\WorkerMock.cs $worker -Encoding UTF8
    (Get-Content .\src\Options.cs -Encoding UTF8 -Raw).Replace('new DisplayApi()', 'new FakeApi()') | Set-Content .\bin\OptionsMock.cs -Encoding UTF8
    $rest = @($sources | Where-Object { $_ -notmatch '\\(RouteWorker|Options)\.cs$' })
    $cases = @('LayoutCheck','LiveCheck','DashboardCheck','DeskCheck','OperationsCheck')
    if (!$Quick) { $cases += 'Tests' }
    foreach ($case in $cases) {
        $exe = ".\bin\$case.exe"
        $files = @(Get-ChildItem .\tests\*.cs | ForEach-Object { $_.FullName })
        & $csc /target:exe "/out:$exe" "/main:$case" @common @rest bin\WorkerMock.cs bin\OptionsMock.cs @files
        if ($LASTEXITCODE) { throw "$case compile" }
        if ($case -eq 'OperationsCheck' -and !$Quick) {
            $fixtureFiles = foreach ($n in 1..3) {
                $target = Join-Path "$PSScriptRoot\bin" ("Fixture"+[guid]::NewGuid().ToString('N').Substring(0,10)+".exe")
                & $csc /nologo /codepage:65001 /target:winexe /main:WatchFixture "/out:$target" @common @rest bin\WorkerMock.cs bin\OptionsMock.cs @files | Out-Host
                if ($LASTEXITCODE) { throw 'Fixture build failed' }
                $target
            }
            & $exe @fixtureFiles
        } elseif ($Probe -and $case -eq 'DashboardCheck') { & $exe --probe } else { & $exe }
        if ($LASTEXITCODE) { throw "$case failed" }
    }
} finally { Pop-Location }
