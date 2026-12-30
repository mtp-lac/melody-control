[CmdletBinding()]
param(
    [switch]$Offline,
    [switch]$SkipTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'Melody Control must be built on Windows with the .NET 10 SDK.'
}

$repoRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$dotnetCommand = Get-Command dotnet -CommandType Application -ErrorAction Stop
$runtime = 'win-x64'
$packageName = 'Melody-Control-win-x64'
$appProject = Join-Path $repoRoot 'src/Melody.Control/Melody.Control.csproj'
$testProject = Join-Path $repoRoot 'tests/Melody.Tests/Melody.Tests.csproj'
$uiTestProject = Join-Path $repoRoot 'tests/Melody.UiSmoke/Melody.UiSmoke.csproj'
$readme = Join-Path $repoRoot 'README.md'
$usageGuide = Join-Path $repoRoot 'docs/USAGE.md'
$configName = if ($Offline) { 'NuGet.Offline.Config' } else { 'NuGet.Config' }
$nugetConfig = Join-Path $repoRoot $configName
$buildRoot = Join-Path $repoRoot '.build'
$distRoot = Join-Path $repoRoot 'dist'
$publishDirectory = [IO.Path]::GetFullPath((Join-Path $distRoot $packageName))
$zipPath = Join-Path $distRoot ($packageName + '.zip')
$checksumsPath = Join-Path $distRoot 'SHA256SUMS.txt'

foreach ($requiredFile in @($appProject, $readme, $usageGuide, $nugetConfig)) {
    if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) {
        throw "Required build input is missing: $requiredFile"
    }
}
if (-not $SkipTests) {
    foreach ($project in @($testProject, $uiTestProject)) {
        if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { throw "Test project is missing: $project" }
    }
}
if ($Offline) {
    $offlineFeed = Join-Path $buildRoot 'nuget-feed'
    if (-not (Test-Path -LiteralPath $offlineFeed -PathType Container)) {
        throw "Offline restore requires the local package feed at $offlineFeed. Use the normal build first or supply the required .nupkg files."
    }
}

function Invoke-DotNet {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    & $dotnetCommand.Source @Arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $exitCode."
    }
}

$environmentNames = @('DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_CLI_HOME', 'NUGET_PACKAGES')
$previousEnvironment = @{}
foreach ($name in $environmentNames) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
$locationPushed = $false

try {
    [Environment]::SetEnvironmentVariable('DOTNET_CLI_TELEMETRY_OPTOUT', '1', 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_CLI_HOME', (Join-Path $buildRoot 'dotnet'), 'Process')
    [Environment]::SetEnvironmentVariable('NUGET_PACKAGES', (Join-Path $buildRoot 'packages'), 'Process')
    New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null
    Push-Location -LiteralPath $repoRoot
    $locationPushed = $true

    if (-not $SkipTests) {
        Invoke-DotNet -Arguments @('restore', $testProject, '--configfile', $nugetConfig, '-r', $runtime)
        # These protocol/model tests use fixtures and fakes; no attached device is used.
        Invoke-DotNet -Arguments @('run', '--project', $testProject, '--no-restore', '-c', 'Release', '-r', $runtime)
        # Exercise WPF controls without connecting to USB or opening a desktop window.
        Invoke-DotNet -Arguments @('restore', $uiTestProject, '--configfile', $nugetConfig, '-r', $runtime)
        $uiResult = Join-Path $buildRoot 'ui/gui-smoke.json'
        try {
            Invoke-DotNet -Arguments @('run', '--project', $uiTestProject, '--no-restore', '-c', 'Release', '-r', $runtime, '--', '--simulate')
        }
        catch {
            if (Test-Path -LiteralPath $uiResult) {
                Get-Content -LiteralPath $uiResult -Raw | ConvertFrom-Json | Select-Object -Property * -ExcludeProperty connectedSummary | Format-List | Out-Host
            }
            throw
        }
        Write-Host 'Simulated WPF checks passed.'
    }

    Invoke-DotNet -Arguments @('restore', $appProject, '--configfile', $nugetConfig, '-r', $runtime, '-p:SelfContained=true')

    # Only replace this build's known output folder. Reject directory links before
    # any recursive removal so a redirected dist path cannot affect other files.
    $expectedDirectory = [IO.Path]::GetFullPath((Join-Path $repoRoot ('dist/' + $packageName)))
    if (-not [string]::Equals($publishDirectory, $expectedDirectory, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Refusing to replace an output directory outside the expected package path.'
    }
    foreach ($directory in @($distRoot, $publishDirectory)) {
        if (Test-Path -LiteralPath $directory) {
            $item = Get-Item -LiteralPath $directory -Force
            if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "The build output path must be an ordinary directory: $directory"
            }
        }
    }
    if (Test-Path -LiteralPath $publishDirectory) {
        Remove-Item -LiteralPath $publishDirectory -Recurse -Force
    }
    New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

    Invoke-DotNet -Arguments @('publish', $appProject, '-c', 'Release', '-r', $runtime, '--self-contained', 'true', '--no-restore', '-o', $publishDirectory)
    $executable = Join-Path $publishDirectory 'Melody Control.exe'
    if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
        throw "Publish did not produce the expected executable: $executable"
    }
    Copy-Item -LiteralPath $readme -Destination (Join-Path $publishDirectory 'README.md') -Force
    Copy-Item -LiteralPath $usageGuide -Destination $publishDirectory
    Compress-Archive -LiteralPath $publishDirectory -DestinationPath $zipPath -CompressionLevel Optimal -Force

    $exeHash = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash.ToLowerInvariant()
    $zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksums = "$exeHash  $packageName/Melody Control.exe`n$zipHash  $packageName.zip`n"
    [IO.File]::WriteAllText($checksumsPath, $checksums, [Text.UTF8Encoding]::new($false))

    Write-Host "Portable application: $executable"
    Write-Host "Portable archive:     $zipPath"
    Write-Host "SHA-256 checksums:    $checksumsPath"
}
finally {
    if ($locationPushed) { Pop-Location }
    foreach ($name in $environmentNames) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
}
