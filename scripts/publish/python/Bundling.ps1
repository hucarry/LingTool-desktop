function Copy-PortablePythonRuntime(
    [string]$pythonDir,
    [string]$archivePath,
    [string]$version = "3.12.10",
    [string]$runtime = "win-x64"
) {
    if (Test-Path $pythonDir) {
        Remove-Item $pythonDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $pythonDir -Force | Out-Null

    Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $pythonDir)

    # The embeddable distribution disables site-packages by default. Enable it
    # and add an empty site-packages directory so pip-installed tools are found.
    $pthFiles = @(Get-ChildItem -Path $pythonDir -Filter '*._pth' -File -ErrorAction SilentlyContinue)
    if ($pthFiles.Count -eq 0) {
        throw "Portable Python archive did not contain a *._pth file: $archivePath"
    }
    foreach ($pthFile in $pthFiles) {
        $lines = @(Get-Content -LiteralPath $pthFile.FullName)
        $updated = $lines | ForEach-Object {
            if ($_ -match '^\s*#\s*import\s+site\s*$') { 'import site' } else { $_ }
        }
        Set-Content -LiteralPath $pthFile.FullName -Value $updated -Encoding ASCII
    }

    New-Item -ItemType Directory -Path (Join-Path $pythonDir "Lib\site-packages") -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $pythonDir "Scripts") -Force | Out-Null

    # Enrich bundled embeddable Python with Tkinter support
    Ensure-PortablePythonTkinter -pythonDir $pythonDir -version $version -runtime $runtime
}

# Kept for callers that explicitly provide a vetted, non-Conda full install.
function Copy-FullPythonRuntime([string]$pythonDir, [string]$sourcePythonRoot) {
    throw 'Full Python directory bundling is disabled. Use the official embeddable ZIP via -PortablePythonZipPath.'
}
