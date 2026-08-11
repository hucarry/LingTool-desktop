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

    $sitePackagesDir = Join-Path $pythonDir "Lib\site-packages"
    New-Item -ItemType Directory -Path $sitePackagesDir -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $pythonDir "Scripts") -Force | Out-Null

    # Add toolhub.pth so embeddable Python automatically injects script directory, cwd, and PYTHONPATH into sys.path
    $toolhubPthPath = Join-Path $sitePackagesDir "toolhub.pth"
    $toolhubPthContent = 'import os, sys; p = os.environ.get("PYTHONPATH"); [sys.path.insert(0, x) for x in reversed(p.split(os.pathsep)) if x and x not in sys.path] if p else None; cwd = os.getcwd(); sys.path.insert(0, cwd) if cwd and cwd not in sys.path else None; s = sys.argv[0] if len(sys.argv) > 0 and sys.argv[0] else None; sdir = os.path.dirname(os.path.abspath(s)) if s and not s.startswith("-") and os.path.exists(s) else None; sys.path.insert(0, sdir) if sdir and sdir not in sys.path else None'
    Set-Content -LiteralPath $toolhubPthPath -Value $toolhubPthContent -Encoding ASCII

    # Enrich bundled embeddable Python with Tkinter support
    Ensure-PortablePythonTkinter -pythonDir $pythonDir -version $version -runtime $runtime
}

# Kept for callers that explicitly provide a vetted, non-Conda full install.
function Copy-FullPythonRuntime([string]$pythonDir, [string]$sourcePythonRoot) {
    throw 'Full Python directory bundling is disabled. Use the official embeddable ZIP via -PortablePythonZipPath.'
}
