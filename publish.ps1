param(
    [string]$Runtime = "win-x64",
    [string]$Configuration = "Release",
    [string]$OutputRoot = "publish",
    [string]$BundledPythonSourcePath = "",
    [switch]$AllowCondaPythonSource,
    [bool]$BundlePortablePython = $true,
    [bool]$BundlePortablePip = $true,
    [string]$PortablePythonVersion = "3.12.10",
    [string]$PortablePythonZipPath = "",
    [int]$MaxPortablePythonSizeMB = 350,
    [string]$GetPipScriptPath = "",
    [string]$PortablePipIndexUrl = "",
    [string[]]$PortablePipArgs = @(),
    [switch]$NoBundlePortablePython,
    [switch]$NoBundlePortablePip,
    [switch]$NoFrontendInstall,
    [switch]$NoFrontendBuild,
    [switch]$NoHostRegression,
    [switch]$NoClean,
    [switch]$OpenOutput
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$frontendDir = Join-Path $projectRoot "frontend"
$backendProject = Join-Path $projectRoot "ToolHub.App/ToolHub.App.csproj"
$outputDir = Join-Path $projectRoot (Join-Path $OutputRoot $Runtime)
$publishScriptRoot = Join-Path $projectRoot "scripts\publish"

. (Join-Path $publishScriptRoot "Common.ps1")
. (Join-Path $publishScriptRoot "Frontend.ps1")
. (Join-Path $publishScriptRoot "PythonRuntime.ps1")
. (Join-Path $publishScriptRoot "Policy.ps1")

function Resolve-PublishOptions {
    param(
        [string]$Runtime,
        [bool]$BundlePortablePython,
        [bool]$BundlePortablePip,
        [switch]$NoBundlePortablePython,
        [switch]$NoBundlePortablePip,
        [string]$BundledPythonSourcePath,
        [switch]$AllowCondaPythonSource,
        [string]$PortablePythonZipPath,
        [string]$PortablePythonVersion,
        [int]$MaxPortablePythonSizeMB,
        [string]$GetPipScriptPath,
        [string]$PortablePipIndexUrl,
        [string[]]$PortablePipArgs
    )

    $resolved = [ordered]@{
        Runtime = $Runtime
        BundlePortablePython = $BundlePortablePython
        BundlePortablePip = $BundlePortablePip
        BundledPythonSourcePath = $BundledPythonSourcePath
        AllowCondaPythonSource = [bool]$AllowCondaPythonSource
        PortablePythonZipPath = $PortablePythonZipPath
        PortablePythonVersion = $PortablePythonVersion
        MaxPortablePythonSizeMB = $MaxPortablePythonSizeMB
        GetPipScriptPath = $GetPipScriptPath
        PortablePipIndexUrl = $PortablePipIndexUrl
        PortablePipArgs = @($PortablePipArgs)
    }

    if ($NoBundlePortablePython) {
        $resolved.BundlePortablePython = $false
    }

    if ($NoBundlePortablePip) {
        $resolved.BundlePortablePip = $false
    }

    if ($resolved.Runtime -notin @('win-x64', 'win-x86', 'win-arm64')) {
        throw "publish.ps1 supports win-x64, win-x86 and win-arm64 runtimes."
    }

    if (-not $resolved.BundlePortablePython -and $resolved.BundlePortablePip) {
        Write-Warn "BundlePortablePip requires BundlePortablePython. Portable pip bundling will be skipped."
        $resolved.BundlePortablePip = $false
    }

    if ($resolved.BundlePortablePython -and $resolved.PortablePythonVersion -notmatch '^3\.(?:1[2-9]|[2-9]\d)\.\d+$') {
        throw "PortablePythonVersion must be a Python 3 patch release with an embeddable runtime (3.12 or newer)."
    }

    if ($resolved.BundlePortablePython -and $resolved.MaxPortablePythonSizeMB -le 0) {
        throw "MaxPortablePythonSizeMB must be greater than zero."
    }

    if ($resolved.BundlePortablePython -and $resolved.AllowCondaPythonSource) {
        Write-Warn "AllowCondaPythonSource is deprecated and ignored. Publish always uses a dedicated embeddable Python runtime."
        $resolved.AllowCondaPythonSource = $false
    }

    if ($resolved.BundlePortablePython -and
        -not [string]::IsNullOrWhiteSpace($resolved.BundledPythonSourcePath) -and
        -not [string]::IsNullOrWhiteSpace($resolved.PortablePythonZipPath)) {
        throw "Specify only -PortablePythonZipPath. BundledPythonSourcePath is a deprecated compatibility alias."
    }

    if ($resolved.BundlePortablePython -and -not [string]::IsNullOrWhiteSpace($resolved.BundledPythonSourcePath)) {
        Write-Warn "BundledPythonSourcePath is deprecated; use PortablePythonZipPath with an embeddable ZIP."
    }

    if (-not $resolved.BundlePortablePython -and -not [string]::IsNullOrWhiteSpace($resolved.BundledPythonSourcePath)) {
        Write-Warn "BundledPythonSourcePath is ignored because portable Python bundling is disabled."
    }

    if (-not $resolved.BundlePortablePython -and $resolved.AllowCondaPythonSource) {
        Write-Warn "AllowCondaPythonSource has no effect because portable Python bundling is disabled."
    }

    if (-not $resolved.BundlePortablePip -and -not [string]::IsNullOrWhiteSpace($resolved.GetPipScriptPath)) {
        Write-Warn "GetPipScriptPath is ignored because bundled pip installation is disabled."
    }

    if (-not $resolved.BundlePortablePip -and -not [string]::IsNullOrWhiteSpace($resolved.PortablePipIndexUrl)) {
        Write-Warn "PortablePipIndexUrl is ignored because bundled pip installation is disabled."
    }

    if (-not $resolved.BundlePortablePip -and $resolved.PortablePipArgs.Count -gt 0) {
        Write-Warn "PortablePipArgs are ignored because bundled pip installation is disabled."
    }

    return [pscustomobject]$resolved
}

function Invoke-PublishFrontend([string]$frontendDir, [switch]$NoFrontendInstall, [switch]$NoFrontendBuild) {
    if ($NoFrontendBuild) {
        return
    }

    Push-Location $frontendDir
    try {
        if (-not $NoFrontendInstall) {
            Invoke-FrontendInstall $frontendDir
        }
        else {
            Assert-FrontendDependenciesAvailable $frontendDir
        }

        Run-Step "Build frontend (npm run build)" {
            Invoke-NpmCommand -arguments @("run", "build") -context "npm run build"
        }
    }
    finally {
        Pop-Location
    }
}

function Invoke-PublishBackend([string]$backendProject, [string]$runtime, [string]$configuration, [string]$outputDir) {
    Run-Step "Build backend for host regression (dotnet build Debug)" {
        dotnet build $backendProject -c Debug
        Assert-LastExitCode "dotnet build Debug"
    }

    $publishArgs = @(
        "publish", $backendProject,
        "-c", $configuration,
        "-r", $runtime,
        "-o", $outputDir,
        "-p:SelfContained=true",
        "-p:PublishSingleFile=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:IncludeAllContentForSelfExtract=true",
        "-p:EnableCompressionInSingleFile=true"
    )

    Run-Step "Publish backend (dotnet publish)" {
        dotnet @publishArgs
        Assert-LastExitCode "dotnet publish"
    }
}

function Invoke-PublishPythonBundle(
    [bool]$bundlePortablePython,
    [bool]$bundlePortablePip,
    [string]$outputDir,
    [string]$bundledPythonSourcePath,
    [string]$portablePythonZipPath,
    [string]$portablePythonVersion,
    [string]$runtime,
    [int]$maxPortablePythonSizeMB,
    [string]$getPipScriptPath,
    [string]$portablePipIndexUrl,
    [string[]]$portablePipArgs
) {
    if (-not $bundlePortablePython) {
        return $null
    }

    $portablePythonDir = Join-Path $outputDir "python"
    $zipSource = if (-not [string]::IsNullOrWhiteSpace($portablePythonZipPath)) { $portablePythonZipPath } else { $bundledPythonSourcePath }
    $bundledPython = Resolve-PortablePythonSource -manualZipPath $zipSource -version $portablePythonVersion -runtime $runtime
    Write-Info "Bundled Python source: $($bundledPython.ArchivePath)"

    $null = Run-Step "Bundle dedicated Python runtime" {
        Copy-PortablePythonRuntime -pythonDir $portablePythonDir -archivePath $bundledPython.ArchivePath -version $portablePythonVersion -runtime $runtime
    }

    if ($bundlePortablePip) {
        $null = Run-Step "Ensure pip in bundled Python" {
            Ensure-PortablePythonPip -pythonDir $portablePythonDir -getPipScriptPath $getPipScriptPath -pipIndexUrl $portablePipIndexUrl -pipArgs $portablePipArgs
        }
    }

    $runtimeBytes = (Get-ChildItem -Path $portablePythonDir -File -Recurse | Measure-Object -Property Length -Sum).Sum
    $runtimeSizeMB = [Math]::Round($runtimeBytes / 1MB, 2)
    Write-Info "Bundled Python size: $runtimeSizeMB MB (limit: $maxPortablePythonSizeMB MB)"
    if ($runtimeSizeMB -gt $maxPortablePythonSizeMB) {
        throw "Bundled Python is $runtimeSizeMB MB, exceeding MaxPortablePythonSizeMB=$maxPortablePythonSizeMB. Check the runtime source and packaged dependencies."
    }
    $bundledPython | Add-Member -NotePropertyName RuntimeSizeMB -NotePropertyValue $runtimeSizeMB

    return $bundledPython
}

function Assert-PublishOutput([string]$outputDir, [bool]$bundlePortablePython) {
    if (-not (Test-Path $outputDir)) {
        throw "Publish output directory was not created: $outputDir"
    }

    $manifestPath = Join-Path $outputDir "release-manifest.txt"
    if (-not (Test-Path $manifestPath)) {
        throw "Release manifest was not written: $manifestPath"
    }

    if ($bundlePortablePython) {
        $pythonExe = Join-Path $outputDir "python\python.exe"
        if (-not (Test-Path $pythonExe)) {
            throw "Bundled Python runtime was not found: $pythonExe"
        }
    }
}

function Get-PythonSourceSummary([object]$bundledPython) {
    if ($null -eq $bundledPython) {
        return ""
    }

    $archiveProperty = $bundledPython.PSObject.Properties["ArchivePath"]
    if ($null -eq $archiveProperty -or [string]::IsNullOrWhiteSpace([string]$archiveProperty.Value)) {
        return ""
    }

    return [string]$archiveProperty.Value
}

function Get-PythonSizeSummary([object]$bundledPython) {
    if ($null -eq $bundledPython) { return "" }
    $sizeProperty = $bundledPython.PSObject.Properties["RuntimeSizeMB"]
    if ($null -eq $sizeProperty) { return "" }
    return [string]$sizeProperty.Value
}

$resolvedPublishOptions = Resolve-PublishOptions `
    -Runtime $Runtime `
    -BundlePortablePython $BundlePortablePython `
    -BundlePortablePip $BundlePortablePip `
    -NoBundlePortablePython:$NoBundlePortablePython `
    -NoBundlePortablePip:$NoBundlePortablePip `
    -BundledPythonSourcePath $BundledPythonSourcePath `
    -AllowCondaPythonSource:$AllowCondaPythonSource `
    -PortablePythonZipPath $PortablePythonZipPath `
    -PortablePythonVersion $PortablePythonVersion `
    -MaxPortablePythonSizeMB $MaxPortablePythonSizeMB `
    -GetPipScriptPath $GetPipScriptPath `
    -PortablePipIndexUrl $PortablePipIndexUrl `
    -PortablePipArgs $PortablePipArgs

Set-Location $projectRoot

Write-Info "Project root: $projectRoot"
Write-Info "Output directory: $outputDir"
if ($env:CONDA_PREFIX) {
    Write-Warn "Conda environment detected: $($env:CONDA_PREFIX)"
    Write-Warn "If you see unrelated PowerShell/conda Unicode errors, re-run this script with -NoProfile."
}

Write-PublishPolicySummary -bundlePortablePython:$resolvedPublishOptions.BundlePortablePython -bundlePortablePip:$resolvedPublishOptions.BundlePortablePip

Invoke-PublishFrontend -frontendDir $frontendDir -NoFrontendInstall:$NoFrontendInstall -NoFrontendBuild:$NoFrontendBuild

if (-not $NoHostRegression) {
    Invoke-HostRegressionChecks -projectRoot $projectRoot
}

if ((Test-Path $outputDir) -and (-not $NoClean)) {
    Run-Step "Clean output folder: $outputDir" { Remove-DirectoryRobustly $outputDir }
}

Invoke-PublishBackend -backendProject $backendProject -runtime $resolvedPublishOptions.Runtime -configuration $Configuration -outputDir $outputDir

$bundledPython = Invoke-PublishPythonBundle `
    -bundlePortablePython $resolvedPublishOptions.BundlePortablePython `
    -bundlePortablePip $resolvedPublishOptions.BundlePortablePip `
    -outputDir $outputDir `
    -bundledPythonSourcePath $resolvedPublishOptions.BundledPythonSourcePath `
    -portablePythonZipPath $resolvedPublishOptions.PortablePythonZipPath `
    -portablePythonVersion $resolvedPublishOptions.PortablePythonVersion `
    -runtime $resolvedPublishOptions.Runtime `
    -maxPortablePythonSizeMB $resolvedPublishOptions.MaxPortablePythonSizeMB `
    -getPipScriptPath $resolvedPublishOptions.GetPipScriptPath `
    -portablePipIndexUrl $resolvedPublishOptions.PortablePipIndexUrl `
    -portablePipArgs $resolvedPublishOptions.PortablePipArgs

$bundledPythonSourceExe = if ($resolvedPublishOptions.BundlePortablePython) { Get-PythonSourceSummary $bundledPython } else { "" }
$bundledPythonSizeMB = if ($resolvedPublishOptions.BundlePortablePython) { Get-PythonSizeSummary $bundledPython } else { "" }
Write-ReleaseManifest `
    -outputDir $outputDir `
    -runtime $resolvedPublishOptions.Runtime `
    -configuration $Configuration `
    -bundlePortablePython:$resolvedPublishOptions.BundlePortablePython `
    -bundlePortablePip:$resolvedPublishOptions.BundlePortablePip `
    -pythonSourceExe $bundledPythonSourceExe `
    -pythonRuntimeSizeMB $bundledPythonSizeMB

Assert-PublishOutput -outputDir $outputDir -bundlePortablePython:$resolvedPublishOptions.BundlePortablePython

Write-Host ""
Write-Host "Publish completed." -ForegroundColor Green
Write-Host "Output: $outputDir"
Write-Host ""
Write-Host "Distribute the entire folder (exe + deps)." -ForegroundColor Yellow
Write-Host "See release-manifest.txt for the packaged runtime policy." -ForegroundColor Yellow

if ($OpenOutput) {
    Start-Process explorer.exe $outputDir
}
