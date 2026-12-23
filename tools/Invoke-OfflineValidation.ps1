[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [switch] $SkipNative,
    [switch] $SkipDocs,
    # Leaves out the WindowsUiTests. They run without an interactive desktop
    # too: the one case that needs one (the tray menu taking the foreground)
    # reports SKIP there.
    [switch] $SkipUi,
    # Overrides the C++ platform toolset of the native projects (the projects
    # name v145; a build machine with an older Visual Studio passes e.g. v143).
    [string] $PlatformToolset = ''
)

# Builds every OmsiLaunch project (managed solution, the projects outside the
# solution, the native projects and the native test module) and runs every
# offline test suite. Every suite must report at least one test, a test that
# skipped itself is shown as SKIP, a failing suite prints everything it wrote,
# and a test project under tests\ that no step runs fails the validation.
# It never launches OMSI and never touches an OMSI installation.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$failures = New-Object System.Collections.Generic.List[string]
$results = New-Object System.Collections.Generic.List[object]
$toolset = @()
if ($PlatformToolset) { $toolset = @("-p:PlatformToolset=$PlatformToolset") }

function Invoke-Step([string] $Name, [scriptblock] $Action) {
    Write-Host "== $Name"
    try { & $Action; if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne $null) { throw "exit code $LASTEXITCODE" } }
    catch { $failures.Add("$Name : $_"); Write-Host "FAILED $Name : $_" -ForegroundColor Red }
}

Invoke-Step 'dotnet build OmsiLaunch.sln' { & dotnet build (Join-Path $root 'OmsiLaunch.sln') -c $Configuration --nologo -v q -p:TreatWarningsAsErrors=true | Where-Object { $_ -notmatch 'NETSDK1138' } }
# The x86 projects (plugin, plugin integration tests) are built explicitly:
# the solution configuration does not refresh their x86 outputs.
Invoke-Step 'dotnet build IntegrationTests (x86)' { & dotnet build (Join-Path $root 'tests\OmsiLaunch.IntegrationTests\OmsiLaunch.IntegrationTests.csproj') -c $Configuration --nologo -v q -p:TreatWarningsAsErrors=true | Where-Object { $_ -notmatch 'NETSDK1138' } }

if (-not $SkipNative) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { $failures.Add('MSBuild (VC++ toolset) was not found; native projects were not built.') }
    else {
        Invoke-Step 'Native.x86 (Win32)' { & $msbuild (Join-Path $root 'src\OmsiLaunch.Native.x86\OmsiLaunch.Native.x86.vcxproj') -p:Configuration=$Configuration -p:Platform=Win32 -nologo -v:q @toolset }
        Invoke-Step 'Bootstrapper (x64)' { & $msbuild (Join-Path $root 'tools\OmsiLaunch.Bootstrapper\OmsiLaunch.Bootstrapper.vcxproj') -p:Configuration=$Configuration -p:Platform=x64 -nologo -v:q @toolset }
        Invoke-Step 'WindowsHost (x64)' { & $msbuild (Join-Path $root 'tools\OmsiLaunch.Bootstrapper\OmsiLaunch.WindowsHost.vcxproj') -p:Configuration=$Configuration -p:Platform=x64 -nologo -v:q @toolset }
        # Native module component used by the plugin integration tests (never packaged).
        Invoke-Step 'Module.NativeTest (Win32)' { & $msbuild (Join-Path $root 'tests\OmsiLaunch.Module.NativeTest\OmsiLaunch.Module.NativeTest.vcxproj') -p:Configuration=Release -p:Platform=Win32 -nologo -v:q @toolset }
    }
}

# Records what a suite reported and enforces the rules every suite follows:
# a non-zero exit code or a FAIL line fails it, and so does reporting no test
# at all (a suite that ran nothing must not look like a suite that passed).
function Add-SuiteResult([string] $Name, [string[]] $Lines, [int] $ExitCode) {
    if ($null -eq $Lines) { $Lines = @() }
    $passed = @($Lines | Where-Object { $_ -match '^PASS\b' }).Count
    $failed = @($Lines | Where-Object { $_ -match '^FAIL\b' }).Count
    $skipped = @($Lines | Where-Object { $_ -match '^SKIP\b' })
    $results.Add([pscustomobject]@{ Name = $Name; Passed = $passed; Failed = $failed; Skipped = $skipped; ExitCode = $ExitCode })
    if ($ExitCode -ne 0 -or $failed -ne 0) {
        # The lines between the verdicts carry the reason of a failure.
        $Lines | ForEach-Object { Write-Host "  $_" }
        throw "$Name reported failures (exit code $ExitCode, $failed FAIL)"
    }
    $Lines | Where-Object { $_ -match '^(PASS|SKIP)\b' } | ForEach-Object { Write-Host "  $_" }
    if ($passed -eq 0) { throw "$Name reported no test" }
}

# Runs a program and returns what it wrote, one string per line; its exit code
# stays in $LASTEXITCODE. Windows PowerShell 5.1 turns redirected stderr of a
# native command into a terminating error under ErrorActionPreference=Stop, so
# the capture runs with Continue.
function Invoke-Captured([string] $Program, [string[]] $Arguments) {
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { return @(& $Program @Arguments 2>&1 | ForEach-Object { "$_" }) }
    finally { $ErrorActionPreference = $previous }
}

function Invoke-Suite([string] $Project) {
    $bin = Join-Path $root "artifacts\bin\$Project"
    $exe = Get-ChildItem -LiteralPath $bin -Recurse -Filter "$Project.exe" | Where-Object { $_.FullName -match "\\$Configuration\\" } | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (-not $exe) { throw "no $Configuration build of $Project" }
    $output = Invoke-Captured $exe.FullName @()
    $exit = $LASTEXITCODE
    $global:LASTEXITCODE = 0
    Add-SuiteResult $Project $output $exit
}

$suites = @('OmsiLaunch.TestHost', 'OmsiLaunch.UnitTests', 'OmsiLaunch.IntegrationTests', 'OmsiLaunch.ProfileTests', 'OmsiLaunch.ModuleTests')
if (-not $SkipUi) { $suites += 'OmsiLaunch.WindowsUiTests' }
foreach ($suite in $suites) {
    Invoke-Step $suite { Invoke-Suite $suite }
}
if (-not $SkipDocs) { Invoke-Step 'OmsiLaunch.DocumentationTests' { Invoke-Suite 'OmsiLaunch.DocumentationTests' } }
# Packaging regression: candidate package under artifacts\candidate (never
# artifacts\release), integrity self-check and negative cases. Requires the
# native builds above.
if (-not $SkipNative) {
    Invoke-Step 'Packaging pipeline' {
        $output = Invoke-Captured 'powershell' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'Test-PackagingPipeline.ps1'))
        $exit = $LASTEXITCODE
        $global:LASTEXITCODE = 0
        Add-SuiteResult 'Packaging pipeline' $output $exit
    }
}

# Every test project of the repository is one of the suites above. A project
# added under tests\ and not added here would never run, so that is a failure
# (a suite left out by a switch of this script is not).
$known = @($suites) + @('OmsiLaunch.WindowsUiTests', 'OmsiLaunch.DocumentationTests')
Get-ChildItem -LiteralPath (Join-Path $root 'tests') -Directory | Where-Object { $_.Name -like '*Tests' -and $known -notcontains $_.Name } | ForEach-Object {
    $failures.Add("tests\$($_.Name) is not run by Invoke-OfflineValidation.ps1")
}

Write-Host ''; Write-Host '== Test summary'
$summary = New-Object System.Collections.Generic.List[string]
$summary.Add('| Suite | Passed | Failed | Skipped |'); $summary.Add('| --- | ---: | ---: | ---: |')
foreach ($result in $results) {
    Write-Host ('  {0,-32} passed {1,4}   failed {2,3}   skipped {3,3}' -f $result.Name, $result.Passed, $result.Failed, $result.Skipped.Count)
    $summary.Add("| $($result.Name) | $($result.Passed) | $($result.Failed) | $($result.Skipped.Count) |")
}
$total = ($results | Measure-Object -Property Passed -Sum).Sum
$skippedLines = @($results | ForEach-Object { $_.Skipped })
Write-Host "  $total tests passed in $($results.Count) suites; $($skippedLines.Count) skipped"
if ($skippedLines.Count -ne 0) { $summary.Add(''); $summary.Add('Skipped (the environment lacks what the test needs):'); $summary.Add(''); $skippedLines | ForEach-Object { $summary.Add("- ``$_``") } }
if ($failures.Count -ne 0) { $summary.Add(''); $summary.Add('Failed steps:'); $summary.Add(''); $failures | ForEach-Object { $summary.Add("- $_") } }
# GitHub Actions shows this file on the run's page.
if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $summary -Encoding utf8 }

if ($failures.Count -ne 0) { Write-Host ''; Write-Host 'OFFLINE VALIDATION FAILED' -ForegroundColor Red; $failures | ForEach-Object { Write-Host " - $_" }; exit 1 }
Write-Host ''; Write-Host 'OFFLINE VALIDATION PASSED' -ForegroundColor Green
