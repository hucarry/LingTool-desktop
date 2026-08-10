# Supplying official Tkinter and Tcl/Tk binaries for embeddable Python runtimes

function Get-PortablePythonTkinterMsiUrl([string]$version, [string]$runtime) {
    $arch = switch ($runtime) {
        'win-x86' { 'win32' }
        'win-x64' { 'amd64' }
        'win-arm64' { 'arm64' }
        default { 'amd64' }
    }
    return "https://www.python.org/ftp/python/$version/$arch/tcltk.msi"
}

function Ensure-PortablePythonTkinter(
    [string]$pythonDir,
    [string]$version = "3.12.10",
    [string]$runtime = "win-x64"
) {
    # Check if _tkinter.pyd is already present
    if ((Test-Path (Join-Path $pythonDir "_tkinter.pyd")) -or (Test-Path (Join-Path $pythonDir "DLLs\_tkinter.pyd"))) {
        Write-Host "[INFO] Tkinter dependencies are already present in bundled Python." -ForegroundColor Green
        return
    }

    $cacheDir = Join-Path $projectRoot '.tmp_build\python-cache'
    New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null

    $msiUrl = Get-PortablePythonTkinterMsiUrl -version $version -runtime $runtime
    $msiFileName = "tcltk-$version-$runtime.msi"
    $msiPath = Join-Path $cacheDir $msiFileName

    if (-not (Test-Path $msiPath -PathType Leaf)) {
        Write-Host "[INFO] Downloading matching Tkinter MSI from: $msiUrl" -ForegroundColor Cyan
        try {
            Invoke-WebRequest -Uri $msiUrl -OutFile $msiPath
        }
        catch {
            Write-Host "[WARN] Failed to download Tkinter MSI ($msiUrl). Portable Python will omit Tkinter. $($_.Exception.Message)" -ForegroundColor Yellow
            return
        }
    }

    $extractTarget = Join-Path $cacheDir "tcltk-$version-$runtime-extracted"
    if (Test-Path $extractTarget) {
        Remove-Item $extractTarget -Recurse -Force
    }
    New-Item -ItemType Directory -Path $extractTarget -Force | Out-Null

    Write-Host "[INFO] Extracting official Tkinter components..." -ForegroundColor Cyan
    $msiProc = Start-Process msiexec.exe -ArgumentList "/a `"$msiPath`" /qb TARGETDIR=`"$extractTarget`"" -Wait -PassThru
    if ($msiProc.ExitCode -ne 0) {
        Write-Host "[WARN] Failed to extract Tkinter MSI (ExitCode=$($msiProc.ExitCode)). Portable Python will omit Tkinter." -ForegroundColor Yellow
        return
    }

    # 1. Copy DLLs (_tkinter.pyd, tcl86t.dll, tk86t.dll, zlib1.dll)
    $dllSourceDir = Join-Path $extractTarget "DLLs"
    if (Test-Path $dllSourceDir) {
        Copy-Item -Path "$dllSourceDir\*" -Destination $pythonDir -Force -ErrorAction SilentlyContinue
        $dllsSubdir = Join-Path $pythonDir "DLLs"
        New-Item -ItemType Directory -Path $dllsSubdir -Force | Out-Null
        Copy-Item -Path "$dllSourceDir\*" -Destination $dllsSubdir -Force -ErrorAction SilentlyContinue
    }

    # 2. Copy Lib/tkinter
    $libTkinterSource = Join-Path $extractTarget "Lib\tkinter"
    if (Test-Path $libTkinterSource) {
        $libTarget = Join-Path $pythonDir "Lib\tkinter"
        New-Item -ItemType Directory -Path (Split-Path -Parent $libTarget) -Force | Out-Null
        Copy-Item -Path $libTkinterSource -Destination $libTarget -Recurse -Force -ErrorAction SilentlyContinue
    }

    # 3. Copy tcl directory
    $tclSourceDir = Join-Path $extractTarget "tcl"
    if (Test-Path $tclSourceDir) {
        $tclTarget = Join-Path $pythonDir "tcl"
        New-Item -ItemType Directory -Path $tclTarget -Force | Out-Null
        Copy-Item -Path "$tclSourceDir\*" -Destination $tclTarget -Recurse -Force -ErrorAction SilentlyContinue
    }

    # 4. Ensure _pth file contains Lib, DLLs, and .
    $pthFiles = @(Get-ChildItem -Path $pythonDir -Filter '*._pth' -File -ErrorAction SilentlyContinue)
    foreach ($pthFile in $pthFiles) {
        $lines = @(Get-Content -LiteralPath $pthFile.FullName)
        if ($lines -notcontains 'Lib') {
            $lines += 'Lib'
        }
        if ($lines -notcontains 'DLLs') {
            $lines += 'DLLs'
        }
        if ($lines -notcontains '.') {
            $lines += '.'
        }
        Set-Content -LiteralPath $pthFile.FullName -Value $lines -Encoding ASCII
    }

    Write-Host "[INFO] Tkinter dependencies successfully bundled into portable Python." -ForegroundColor Green
}
