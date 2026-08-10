Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$appBin = Join-Path $repoRoot 'ToolHub.App\bin\Debug\net10.0'
$runtimeConfig = Join-Path $appBin 'ToolHub.App.runtimeconfig.json'
$sourceFiles = Get-ChildItem $PSScriptRoot -Filter HostRegressionTests*.cs | ForEach-Object { $_.FullName }
$globalUsingsPath = Join-Path $PSScriptRoot 'ToolHub.GlobalUsings.cs'
$outputPath = Join-Path $appBin 'ToolHub.App.SourceTests.dll'
$outputRuntimeConfig = Join-Path $appBin 'ToolHub.App.SourceTests.runtimeconfig.json'

if (-not (Test-Path $runtimeConfig)) {
    throw "Runtime config not found: $runtimeConfig"
}

$env:DOTNET_CLI_HOME = Join-Path $repoRoot '.tmp_dotnet'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
[System.IO.Directory]::CreateDirectory($env:DOTNET_CLI_HOME) | Out-Null

$sdkRoot = 'C:\Program Files\dotnet\sdk'
$refRoot = 'C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref'
$sharedRoot = 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App'
$sdkPath = Get-ChildItem $sdkRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
$refPath = Get-ChildItem $refRoot -Directory | Where-Object { $_.Name -like '10.*' } | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
$sharedPath = Get-ChildItem $sharedRoot -Directory | Where-Object { $_.Name -like '10.*' } | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName

if (-not $sdkPath) {
    throw 'No .NET SDK was found.'
}

if (-not $refPath) {
    throw 'No .NET 10 reference pack was found.'
}

if (-not $sharedPath) {
    throw 'No .NET 10 shared runtime was found.'
}

$cscPath = Join-Path $sdkPath 'Roslyn\bincore\csc.dll'
$refNet10Path = Join-Path $refPath 'ref\net10.0'
$codePagesPath = Join-Path $sharedPath 'System.Text.Encoding.CodePages.dll'
$photinoPath = Join-Path $appBin 'Photino.NET.dll'
$ptyPath = Join-Path $appBin 'Pty.Net.dll'
$processArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
$runtimeIdentifier = switch ($processArchitecture) {
    'x64' { 'win-x64' }
    'x86' { 'win-x86' }
    'arm64' { 'win-arm64' }
    default { throw "Unsupported process architecture for offline tests: $processArchitecture" }
}
$sqliteNativePath = Join-Path $appBin "runtimes\$runtimeIdentifier\native\e_sqlite3.dll"

if (-not (Test-Path $cscPath)) {
    throw "Roslyn compiler not found: $cscPath"
}

if (-not (Test-Path $refNet10Path)) {
    throw "Reference assemblies not found: $refNet10Path"
}

foreach ($requiredPath in @($codePagesPath, $photinoPath, $ptyPath, $sqliteNativePath)) {
    if (-not (Test-Path $requiredPath)) {
        throw "Required reference not found: $requiredPath"
    }
}

$appSourceFiles = Get-ChildItem (Join-Path $repoRoot 'ToolHub.App') -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\bin\\|\\obj\\' } |
    Sort-Object FullName |
    Select-Object -ExpandProperty FullName

# Scan and reference all dlls in the app bin directory (except the main app itself and tests)
$extraReferences = Get-ChildItem $appBin -Filter *.dll |
    Where-Object { $_.Name -notin @('ToolHub.App.dll', 'ToolHub.App.Tests.dll', 'ToolHub.App.SourceTests.dll', 'e_sqlite3.dll') } |
    ForEach-Object { "-r:$($_.FullName)" }

$referenceArgs = Get-ChildItem $refNet10Path -Filter *.dll | ForEach-Object { "-r:$($_.FullName)" }
$compileArgs = @(
    $cscPath,
    '/nologo',
    '/target:exe',
    '/langversion:latest',
    '/nullable:enable',
    '/define:HOST_REGRESSION_CONSOLE',
    '/main:HostRegressionTests',
    "/out:$outputPath",
    "-r:$codePagesPath"
) + $extraReferences + $referenceArgs + $appSourceFiles + @(
    $globalUsingsPath
) + $sourceFiles

& dotnet @compileArgs
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}

Copy-Item $runtimeConfig $outputRuntimeConfig -Force
Copy-Item $sqliteNativePath (Join-Path $appBin 'e_sqlite3.dll') -Force

Push-Location $appBin
try {
    & dotnet exec '.\ToolHub.App.SourceTests.dll'
    if ($LASTEXITCODE -ne 0) {
        throw "Host regression tests failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}
