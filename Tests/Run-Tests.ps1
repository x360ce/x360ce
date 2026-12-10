<#
.SYNOPSIS
    Build and run the x360ce test suite.
.DESCRIPTION
    Uses Visual Studio MSBuild rather than `dotnet test`. The applications' .resx files hold
    bitmaps, which the .NET SDK's MSBuild cannot serialise in-process (MSB3822), so
    `dotnet build` stops there while VS MSBuild succeeds. The MSTest adapter is passed
    explicitly because the package does not copy it into a net462 output folder.
.PARAMETER Interactive
    Also run tests tagged ui-interactive. These launch the applications and need a desktop
    session, so they are excluded by default and must be skipped on a headless agent.
.EXAMPLE
    .\Tests\Run-Tests.ps1
    Runs everything except the interactive UI tests.
.EXAMPLE
    .\Tests\Run-Tests.ps1 -Interactive
    Runs the whole suite, including application launch tests.
#>
[CmdletBinding()]
param(
    [switch]$Interactive,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# vswhere is asked first because it is the supported way to find an installation. It
# reports nothing when the installer's instance record is missing, which happens after
# some upgrades and after the package cache is cleaned, even though Visual Studio itself
# works. The folders it would have pointed at are then searched directly rather than
# failing on a machine which can build perfectly well.
function Find-VsTool {
    param(
        [Parameter(Mandatory = $true)][string]$Pattern,
        [Parameter(Mandatory = $true)][string]$Name
    )
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $found = & $vswhere -latest -prerelease -find $Pattern | Select-Object -First 1
        if ($found) { return $found }
    }
    $roots = @(
        "${env:ProgramFiles}\Microsoft Visual Studio",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio"
    ) | Where-Object { Test-Path $_ }
    # Newest edition first, so a side by side install picks the same one vswhere would, and
    # the processor specific copies are left out because they are not what vswhere reports.
    $found = Get-ChildItem -Path $roots -Filter (Split-Path -Leaf $Pattern) -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.DirectoryName -notmatch 'amd64|arm64' } |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $found) { throw "$Name not found. Visual Studio is required." }
    return $found.FullName
}

$msbuild = Find-VsTool -Pattern '**\Bin\MSBuild.exe' -Name 'MSBuild.exe'
$vstest = Find-VsTool -Pattern '**\TestWindow\vstest.console.exe' -Name 'vstest.console.exe'

$project = Join-Path $PSScriptRoot 'x360ce.Tests.csproj'
& $msbuild $project -t:restore,build -p:Configuration=$Configuration -v:minimal -nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

# The tests cannot reference x360ce 3, so building them does not build it, and every test of it would be skipped as not built.
$v3 = Join-Path $root 'App.v3/x360ce.App.v3.csproj'
& $msbuild $v3 -t:restore,build -p:Configuration=$Configuration -p:Platform=x64 -v:minimal -nologo
if ($LASTEXITCODE -ne 0) { throw "x360ce 3 build failed." }

# The adapter version must match the MSTest.TestAdapter PackageReference in the csproj.
$version = ([xml](Get-Content $project)).Project.ItemGroup.PackageReference |
    Where-Object { $_.Include -eq 'MSTest.TestAdapter' } | Select-Object -ExpandProperty Version
$adapter = Join-Path $env:USERPROFILE ".nuget\packages\mstest.testadapter\$version\buildTransitive\net462"
if (-not (Test-Path $adapter)) { throw "MSTest adapter $version not found at $adapter" }

$assembly = Join-Path $PSScriptRoot "bin\$Configuration\net462\x360ce.Tests.dll"
# The settings beside this script give the tests an application domain of their own, with the program's folder and file.
$settings = Join-Path $PSScriptRoot 'Run-Tests.runsettings'
$arguments = @($assembly, "/TestAdapterPath:$adapter", "/Settings:$settings", '/Logger:console;verbosity=normal')
# The load tests run the engine flat out for minutes, and the scratch tests drive the force feedback of the wheel and the
# pad attached to this computer, so both run only when asked for by their own filter.
if ($Interactive) {
    $arguments += '/TestCaseFilter:TestCategory!=load&TestCategory!=scratch'
} else {
    $arguments += '/TestCaseFilter:TestCategory!=ui-interactive&TestCategory!=load&TestCategory!=scratch'
    Write-Host 'Skipping ui-interactive tests. Pass -Interactive to include them.' -ForegroundColor DarkGray
}

& $vstest @arguments
exit $LASTEXITCODE
